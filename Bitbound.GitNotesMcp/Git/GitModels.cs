namespace Bitbound.GitNotesMcp.Git;

/// <summary>
/// Where the working copy stands against the remote branch. Only Diverged needs a manual merge.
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
  Diverged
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
  VaultSyncState? SyncState);

public sealed record PushResult(string Remote, string Branch, int Ahead, int Behind, bool Pushed, string? CheckpointCommit);

public sealed record TagResult(string Name, string Commit, bool Pushed, string? CheckpointCommit);

public sealed record CheckpointResult(
  bool Attempted,
  bool Committed,
  bool Pushed,
  string? Commit,
  string? Error,
  int? ChangedLines)
{
  public static CheckpointResult None { get; } = new(false, false, false, null, null, null);
}
