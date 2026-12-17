using Bitbound.GitNotesMcp.Configuration;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace Bitbound.GitNotesMcp.Git;

/// <summary>
/// Keeps the working copy fresh for read operations by fast-forwarding from the remote,
/// rate limited so a burst of reads performs at most one fetch per interval.
/// </summary>
public sealed class VaultSyncService(
  NotesOptions options,
  GitRepository git,
  VaultLock vaultLock,
  ILogger<VaultSyncService> logger,
  TimeProvider? timeProvider = null)
{
  private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
  private readonly SemaphoreSlim _gate = new(1, 1);
  private VaultSyncState? _degradedState;
  private DateTimeOffset _lastSyncUtc = DateTimeOffset.MinValue;

  /// <summary>
  /// Returns where the working copy ended up, or the last degraded state when no fetch ran, so a stale copy keeps saying so.
  /// </summary>
  public async Task<VaultSyncState?> SyncBeforeReadAsync(CancellationToken cancellationToken = default)
  {
    if (!options.SyncBeforeRead || options.ReadOnly)
    {
      return null;
    }

    if (IsThrottled())
    {
      return _degradedState;
    }

    // A read should never queue behind an in-flight fetch. Serve the local copy instead.
    if (!await _gate.WaitAsync(TimeSpan.Zero, cancellationToken))
    {
      return _degradedState;
    }

    try
    {
      if (IsThrottled())
      {
        return _degradedState;
      }

      _lastSyncUtc = _clock.GetUtcNow();
      try
      {
        await using (await vaultLock.AcquireAsync(cancellationToken))
        {
          var state = await git.SyncAsync(cancellationToken);
          _degradedState = IsDegraded(state) ? state : null;
          return state;
        }
      }
      catch (McpException ex)
      {
        logger.LogWarning(ex, "The pre-read sync could not take the vault lock. Serving the local copy.");
        _degradedState = VaultSyncState.FetchFailed;
        return VaultSyncState.FetchFailed;
      }
    }
    catch (GitCommandException ex)
    {
      logger.LogWarning(ex, "The pre-read sync failed. Serving the local copy.");
      _degradedState = VaultSyncState.FetchFailed;
      return VaultSyncState.FetchFailed;
    }
    finally
    {
      _gate.Release();
    }
  }

  private static bool IsDegraded(VaultSyncState? state) =>
    state is VaultSyncState.Diverged or VaultSyncState.DirtyLocal or VaultSyncState.FetchFailed;

  private bool IsThrottled() =>
    _clock.GetUtcNow() - _lastSyncUtc < TimeSpan.FromSeconds(options.SyncMinSeconds);
}
