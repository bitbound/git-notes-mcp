using Bitbound.GitNotesMcp.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace Bitbound.GitNotesMcp.Git;

/// <summary>
/// Coalesces bursts of automatic checkpoints behind a time window so N writes produce one commit and push.
/// A timer flushes trailing writes and retries a push that failed, and shutdown makes one bounded best-effort flush.
/// </summary>
public sealed class CheckpointScheduler(
  GitRepository git,
  VaultLock vaultLock,
  NotesOptions options,
  ILogger<CheckpointScheduler> logger,
  TimeProvider? timeProvider = null) : BackgroundService
{
  private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
  private readonly SemaphoreSlim _gate = new(1, 1);

  private volatile string? _lastCheckpointError;
  private DateTimeOffset _lastFlushUtc = DateTimeOffset.MinValue;
  private DateTimeOffset _nextRetryUtc = DateTimeOffset.MinValue;
  private volatile bool _pending;

  public bool HasPending => _pending;
  public string? LastCheckpointError => _lastCheckpointError;

  public async Task<CheckpointResult> CheckpointAsync(CancellationToken cancellationToken)
  {
    await _gate.WaitAsync(cancellationToken);
    try
    {
      if (!options.AutoCommit)
      {
        return CheckpointResult.None;
      }

      if (options.AutoFlushSeconds == 0 || WindowElapsed())
      {
        return await RunFlushAsync(force: false, cancellationToken);
      }

      _pending = true;
      return CheckpointResult.DeferredCheckpoint(null);
    }
    finally
    {
      _gate.Release();
    }
  }

  public Task<CheckpointResult> FlushAsync(CancellationToken cancellationToken) =>
    FlushAsync(force: false, cancellationToken);

  public async Task<CheckpointResult> FlushAsync(bool force, CancellationToken cancellationToken)
  {
    await _gate.WaitAsync(cancellationToken);
    try
    {
      return options.AutoCommit ? await RunFlushAsync(force, cancellationToken) : CheckpointResult.None;
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <summary>
  /// Keeps the flush clock coherent when an explicit git tool commits outside the scheduler.
  /// </summary>
  public async Task RecordFlushAsync(CancellationToken cancellationToken)
  {
    await _gate.WaitAsync(cancellationToken);
    try
    {
      _lastFlushUtc = _clock.GetUtcNow();
      _pending = false;
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <summary>
  /// Clears the latched error after a push that ran outside the scheduler succeeded.
  /// </summary>
  public async Task RecordPushAsync(CancellationToken cancellationToken)
  {
    await _gate.WaitAsync(cancellationToken);
    try
    {
      _lastCheckpointError = null;
    }
    finally
    {
      _gate.Release();
    }
  }

  internal async Task TickAsync(CancellationToken cancellationToken)
  {
    var pushRetry = !_pending && PushRetryDue();
    if (!pushRetry && (!_pending || !WindowElapsed()))
    {
      return;
    }

    // Skip rather than block so a mutation already holding the lock can never deadlock the timer.
    if (!await vaultLock.TryAcquireAsync(cancellationToken))
    {
      return;
    }

    try
    {
      if (pushRetry)
      {
        await RunPushRetryAsync(cancellationToken);
      }
      else
      {
        await FlushAsync(cancellationToken);
      }
    }
    finally
    {
      await vaultLock.ReleaseAsync();
    }
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    if ((!options.AutoCommit || options.AutoFlushSeconds == 0) && !options.AutoPush)
    {
      return;
    }

    var interval = TimeSpan.FromSeconds(Math.Clamp(options.AutoFlushSeconds / 4, 1, 5));
    using var timer = new PeriodicTimer(interval);
    try
    {
      while (await timer.WaitForNextTickAsync(stoppingToken))
      {
        await TickAsync(stoppingToken);
      }
    }
    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
    {
    }

    if (_pending)
    {
      try
      {
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await FlushAsync(force: true, shutdown.Token);
      }
      catch (Exception ex)
      {
        logger.LogWarning(ex, "The shutdown flush failed. Pending writes stay on disk for the next checkpoint.");
      }
    }
  }

  private bool PushRetryDue() =>
    options.AutoPush && _lastCheckpointError is not null && _clock.GetUtcNow() >= _nextRetryUtc;

  private async Task<CheckpointResult> RunFlushAsync(bool force, CancellationToken cancellationToken)
  {
    CheckpointResult result;
    try
    {
      await using (await vaultLock.AcquireAsync(cancellationToken))
      {
        result = await git.TryAutoCheckpointAsync(force, cancellationToken);
      }
    }
    catch (McpException ex)
    {
      result = new CheckpointResult(true, false, false, null, ex.Message, null);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      // The note is already on disk; a failing git or lock probe must not fail the whole mutation.
      logger.LogWarning(ex, "The checkpoint attempt failed unexpectedly.");
      result = new CheckpointResult(true, false, false, null, ex.Message, null);
    }

    _lastFlushUtc = _clock.GetUtcNow();
    _pending = false;
    if (result.Attempted)
    {
      _lastCheckpointError = result.Error;
      if (result.Error is not null)
      {
        _nextRetryUtc = _clock.GetUtcNow() + TimeSpan.FromSeconds(options.AutoPushRetrySeconds);
      }
    }

    return result;
  }

  private async Task RunPushRetryAsync(CancellationToken cancellationToken)
  {
    // A retry that cannot take the gate has a mutation ahead of it, and that mutation flushes and pushes anyway.
    if (!await _gate.WaitAsync(TimeSpan.Zero, cancellationToken))
    {
      return;
    }

    try
    {
      string? error = null;
      try
      {
        await using (await vaultLock.AcquireAsync(cancellationToken))
        {
          await git.PushAsync(cancellationToken);
        }
      }
      catch (Exception ex) when (ex is not OperationCanceledException)
      {
        logger.LogWarning(ex, "The push retry failed. The commits stay local.");
        error = ex.Message;
      }

      _lastCheckpointError = error;
      _nextRetryUtc = _clock.GetUtcNow() + TimeSpan.FromSeconds(options.AutoPushRetrySeconds);
    }
    finally
    {
      _gate.Release();
    }
  }

  private bool WindowElapsed() =>
    _clock.GetUtcNow() - _lastFlushUtc >= TimeSpan.FromSeconds(options.AutoFlushSeconds);
}
