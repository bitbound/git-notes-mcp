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
  private DateTimeOffset _lastSyncUtc = DateTimeOffset.MinValue;

  /// <summary>
  /// Returns where the working copy ended up, or null when no fetch ran so the caller knows nothing new was learned.
  /// </summary>
  public async Task<VaultSyncState?> SyncBeforeReadAsync(CancellationToken cancellationToken = default)
  {
    if (!options.SyncBeforeRead || options.ReadOnly)
    {
      return null;
    }

    if (IsThrottled())
    {
      return null;
    }

    // A read should never queue behind an in-flight fetch. Serve the local copy instead.
    if (!await _gate.WaitAsync(TimeSpan.Zero, cancellationToken))
    {
      return null;
    }

    try
    {
      if (IsThrottled())
      {
        return null;
      }

      _lastSyncUtc = _clock.GetUtcNow();
      try
      {
        await using (await vaultLock.AcquireAsync(cancellationToken))
        {
          return await git.SyncAsync(cancellationToken);
        }
      }
      catch (McpException ex)
      {
        logger.LogWarning(ex, "The pre-read sync could not take the vault lock. Serving the local copy.");
        return VaultSyncState.FetchFailed;
      }
    }
    catch (GitCommandException ex)
    {
      logger.LogWarning(ex, "The pre-read sync failed. Serving the local copy.");
      return VaultSyncState.FetchFailed;
    }
    finally
    {
      _gate.Release();
    }
  }

  private bool IsThrottled() =>
    _clock.GetUtcNow() - _lastSyncUtc < TimeSpan.FromSeconds(options.SyncMinSeconds);
}
