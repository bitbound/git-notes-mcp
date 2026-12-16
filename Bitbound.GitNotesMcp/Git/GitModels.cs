namespace Bitbound.GitNotesMcp.Git;

/// <summary>
/// Where the working copy stands against the remote branch. Diverged needs a manual merge and DirtyLocal needs the local changes committed or stashed.
/// </summary>
public enum VaultSyncState
{
  /// <summary>No remote is configured, or it has no such branch yet, so there is nothing to compare against.</summary>
  NoRemoteBranch,
  FetchFailed,
  UpToDate,
  FastForwarded,
  BehindRemote,
  Ahead,
  Diverged,
  /// <summary>Uncommitted notes would be overwritten by the fast-forward, so the working copy stays behind.</summary>
  DirtyLocal
}

public sealed record RepositoryStatus(
  string Branch,
  string? LastCommitHash,
  string? LastCommitSubject,
  string? LastCommitAuthor,
  DateTimeOffset? LastCommitAt,
  bool Dirty,
  int ChangedFiles,
  bool HasUpstream,
  int Ahead,
  int Behind,
  int ChangedLines,
  VaultSyncState? SyncState,
  string? LastCheckpointError = null);

public sealed record PushResult(string Remote, string Branch, int Ahead, int Behind, bool Pushed, string? CheckpointCommit);

public sealed record TagResult(string Name, string Commit, bool Pushed, string? CheckpointCommit);

public sealed record CheckpointResult(
  bool Attempted,
  bool Committed,
  bool Pushed,
  string? Commit,
  string? Error,
  int? ChangedLines,
  bool Deferred = false)
{
  public static CheckpointResult None { get; } = new(false, false, false, null, null, null);

  public static CheckpointResult DeferredCheckpoint(int? changedLines) =>
    new(true, false, false, null, null, changedLines, Deferred: true);
}
