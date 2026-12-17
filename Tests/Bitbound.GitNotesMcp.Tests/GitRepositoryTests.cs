using Bitbound.GitNotesMcp.Configuration;
using Bitbound.GitNotesMcp.Git;
using Bitbound.GitNotesMcp.Notes;

namespace Bitbound.GitNotesMcp.Tests;

public sealed class GitRepositoryTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Initialize_creates_repository_and_setup_files()
  {
    using var vault = new TempVault();
    var git = TestServices.Git(vault.Options);

    await git.InitializeAsync(Ct);

    Assert.True(Directory.Exists(Path.Combine(vault.Root, ".git")));
    Assert.Contains("*.tmp", File.ReadAllText(Path.Combine(vault.Root, ".gitignore")));
    Assert.Contains("*.md text eol=lf", File.ReadAllText(Path.Combine(vault.Root, ".gitattributes")));

    var remote = vault.Run("remote", "get-url", "origin");
    Assert.Equal(0, remote.ExitCode);
    Assert.Equal(vault.RemotePath, remote.Output.Trim());

    var log = vault.Run("log", "--oneline");
    Assert.Contains("Initialize notes vault.", log.Output);
  }

  [Fact]
  public async Task Initialize_disables_signing_in_the_vault()
  {
    using var vault = new TempVault();
    await TestServices.Git(vault.Options).InitializeAsync(Ct);

    Assert.Equal("false", vault.Run("config", "commit.gpgsign").Output.Trim());
    Assert.Equal("false", vault.Run("config", "tag.gpgsign").Output.Trim());
  }

  [Fact]
  public async Task Sync_fast_forwards_remote_commits()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);

    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    Assert.NotNull(await git.CommitAsync("Add a.", Ct));
    await git.PushAsync(Ct);

    var clone = CloneWithIdentity(vault);
    try
    {
      File.WriteAllText(Path.Combine(clone, "b.md"), "b\n");
      Assert.Equal(0, TempVault.Git(clone, "add", "-A").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "commit", "-m", "Add b.").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "push", "origin", "main").ExitCode);

      Assert.Equal(VaultSyncState.FastForwarded, await git.SyncAsync(Ct));
      Assert.True(File.Exists(Path.Combine(vault.Root, "b.md")));

      Assert.Equal(VaultSyncState.UpToDate, await git.SyncAsync(Ct));
    }
    finally
    {
      TempVault.DeleteTree(clone);
    }
  }

  [Fact]
  public async Task Sync_leaves_a_diverged_vault_untouched()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);

    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    Assert.NotNull(await git.CommitAsync("Add a.", Ct));
    await git.PushAsync(Ct);

    var clone = CloneWithIdentity(vault);
    try
    {
      File.WriteAllText(Path.Combine(clone, "b.md"), "b\n");
      Assert.Equal(0, TempVault.Git(clone, "add", "-A").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "commit", "-m", "Add b.").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "push", "origin", "main").ExitCode);

      File.WriteAllText(Path.Combine(vault.Root, "local.md"), "local\n");
      Assert.NotNull(await git.CommitAsync("Add local.", Ct));

      Assert.Equal(VaultSyncState.Diverged, await git.SyncAsync(Ct));
      Assert.False(File.Exists(Path.Combine(vault.Root, "b.md")));
    }
    finally
    {
      TempVault.DeleteTree(clone);
    }
  }

  [Fact]
  public async Task Sync_reports_uncommitted_notes_blocking_the_fast_forward()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);

    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    Assert.NotNull(await git.CommitAsync("Add a.", Ct));
    await git.PushAsync(Ct);

    var clone = CloneWithIdentity(vault);
    try
    {
      File.WriteAllText(Path.Combine(clone, "a.md"), "remote\n");
      Assert.Equal(0, TempVault.Git(clone, "add", "-A").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "commit", "-m", "Change a.").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "push", "origin", "main").ExitCode);

      File.WriteAllText(Path.Combine(vault.Root, "a.md"), "local uncommitted\n");

      Assert.Equal(VaultSyncState.DirtyLocal, await git.SyncAsync(Ct));
      Assert.Equal("local uncommitted\n", File.ReadAllText(Path.Combine(vault.Root, "a.md")));
    }
    finally
    {
      TempVault.DeleteTree(clone);
    }
  }

  [Fact]
  public async Task Sync_survives_an_unreachable_remote()
  {
    using var vault = new TempVault();
    await TestServices.Git(vault.Options).InitializeAsync(Ct);

    var offline = vault.Options with { RemoteUrl = Path.Combine(Path.GetTempPath(), "missing-remote-" + Guid.NewGuid().ToString("N")) };

    Assert.Equal(VaultSyncState.NoRemoteBranch, await TestServices.Git(offline).SyncAsync(Ct));
  }

  [Fact]
  public async Task Status_fetches_before_counting()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);

    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    Assert.NotNull(await git.CommitAsync("Add a.", Ct));
    await git.PushAsync(Ct);

    var clone = CloneWithIdentity(vault);
    try
    {
      File.WriteAllText(Path.Combine(clone, "b.md"), "b\n");
      Assert.Equal(0, TempVault.Git(clone, "add", "-A").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "commit", "-m", "Add b.").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "push", "origin", "main").ExitCode);

      var status = await git.GetStatusAsync(Ct);
      Assert.Equal(VaultSyncState.BehindRemote, status.SyncState);
      Assert.Equal(0, status.Ahead);
      Assert.Equal(1, status.Behind);
    }
    finally
    {
      TempVault.DeleteTree(clone);
    }
  }

  [Fact]
  public async Task Status_reports_a_diverged_vault_as_stuck()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);
    var clone = await DivergeAgainstRemoteAsync(vault, git, "remote\n", Ct);

    try
    {
      var status = await git.GetStatusAsync(Ct);
      Assert.Equal(VaultSyncState.Diverged, status.SyncState);
      Assert.Equal(1, status.Ahead);
      Assert.Equal(1, status.Behind);
    }
    finally
    {
      TempVault.DeleteTree(clone);
    }
  }

  private static string CloneWithIdentity(TempVault vault)
  {
    var clone = Path.Combine(Path.GetTempPath(), "git-notes-clone-" + Guid.NewGuid().ToString("N"));
    Assert.Equal(0, TempVault.Git(Path.GetTempPath(), "clone", vault.RemotePath, clone).ExitCode);
    Assert.Equal(0, TempVault.Git(clone, "config", "user.name", "Other").ExitCode);
    Assert.Equal(0, TempVault.Git(clone, "config", "user.email", "other@example.com").ExitCode);
    return clone;
  }

  [Fact]
  public async Task Initialize_rejects_a_different_remote()
  {
    using var vault = new TempVault();
    await TestServices.Git(vault.Options).InitializeAsync(Ct);

    var other = vault.Options with { RemoteUrl = vault.RemotePath + "-other" };

    var error = await Assert.ThrowsAsync<NotesConfigurationException>(() => TestServices.Git(other).InitializeAsync(Ct));
    Assert.Contains("GIT_NOTES_ALLOW_REMOTE_MISMATCH", error.Message);
  }

  [Fact]
  public async Task Initialize_rejects_a_vault_inside_another_repository()
  {
    using var vault = new TempVault();
    var parent = Path.Combine(vault.Root, "parent");
    Directory.CreateDirectory(parent);
    Assert.Equal(0, TempVault.Git(parent, "init", "-b", "main").ExitCode);

    var nested = Path.Combine(parent, "notes");
    Directory.CreateDirectory(nested);
    var options = vault.Options with { VaultPath = nested };

    var error = await Assert.ThrowsAsync<NotesConfigurationException>(() => TestServices.Git(options).InitializeAsync(Ct));
    Assert.Contains("inside the git repository", error.Message);
  }

  [Fact]
  public async Task Initialize_rejects_a_different_branch()
  {
    using var vault = new TempVault();
    await TestServices.Git(vault.Options).InitializeAsync(Ct);
    Assert.Equal(0, vault.Run("checkout", "-b", "other").ExitCode);

    var error = await Assert.ThrowsAsync<NotesConfigurationException>(() => TestServices.Git(vault.Options).InitializeAsync(Ct));
    Assert.Contains("GIT_NOTES_BRANCH", error.Message);
  }

  [Fact]
  public async Task Commit_returns_null_when_there_is_nothing_to_commit()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);

    Assert.Null(await git.CommitAsync("No changes.", Ct));
  }

  [Fact]
  public async Task Counts_untracked_lines()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);
    File.WriteAllText(Path.Combine(vault.Root, "note.md"), "one\ntwo\nthree\n");

    Assert.Equal(3, await git.CountChangedLinesAsync(Ct));
  }

  [Fact]
  public async Task Auto_checkpoint_waits_for_the_threshold()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 5);
    var (git, _) = await TestServices.CreateAsync(vault, Ct);
    File.WriteAllText(Path.Combine(vault.Root, "note.md"), "one\ntwo\n");

    var result = await git.TryAutoCheckpointAsync(cancellationToken: Ct);

    Assert.False(result.Committed);
    Assert.Equal(2, result.ChangedLines);
  }

  [Fact]
  public async Task Auto_checkpoint_commits_at_the_threshold()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 3);
    var (git, _) = await TestServices.CreateAsync(vault, Ct);
    File.WriteAllText(Path.Combine(vault.Root, "note.md"), "one\ntwo\nthree\n");

    var result = await git.TryAutoCheckpointAsync(cancellationToken: Ct);

    Assert.True(result.Committed);
    Assert.NotNull(result.Commit);
    Assert.Equal(vault.Options.AutoCommitMessage, vault.Run("log", "-1", "--format=%s").Output.Trim());
  }

  [Fact]
  public async Task Commit_pushes_and_tags()
  {
    using var vault = new TempVault(autoPush: true);
    var (git, _) = await TestServices.CreateAsync(vault, Ct);
    File.WriteAllText(Path.Combine(vault.Root, "note.md"), "one\n");

    Assert.NotNull(await git.CommitAsync("Add note.", Ct));
    var push = await git.PushAsync(Ct);
    Assert.True(push.Pushed);
    Assert.Contains("Add note.", vault.RunRemote("log", "--oneline", "main").Output);

    var tag = await git.CreateTagAsync("notes-1", "First notes tag", push: true, cancellationToken: Ct);
    Assert.True(tag.Pushed);
    Assert.Contains("notes-1", vault.RunRemote("tag", "--list").Output);
  }

  [Fact]
  public async Task Tag_commits_pending_changes_then_tags()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);
    File.WriteAllText(Path.Combine(vault.Root, "dirty.md"), "x");

    var tag = await git.CreateTagAsync("dirty", "x", push: false, cancellationToken: Ct);

    Assert.NotNull(tag.CheckpointCommit);
    Assert.Equal(string.Empty, vault.Run("status", "--porcelain").Output.Trim());
    Assert.Equal(tag.Commit, vault.Run("rev-parse", "HEAD").Output.Trim());

    await Assert.ThrowsAsync<GitCommandException>(() =>
      git.CreateTagAsync("dirty", "x", push: false, cancellationToken: Ct));
  }

  [Fact]
  public async Task Push_commits_and_merges_remote_changes()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);

    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    Assert.NotNull(await git.CommitAsync("Add a.", Ct));
    await git.PushAsync(Ct);

    var clone = Path.Combine(Path.GetTempPath(), "git-notes-clone-" + Guid.NewGuid().ToString("N"));
    try
    {
      Assert.Equal(0, TempVault.Git(Path.GetTempPath(), "clone", vault.RemotePath, clone).ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "config", "user.name", "Other").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "config", "user.email", "other@example.com").ExitCode);

      File.WriteAllText(Path.Combine(clone, "b.md"), "b\n");
      Assert.Equal(0, TempVault.Git(clone, "add", "-A").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "commit", "-m", "Add b.").ExitCode);
      Assert.Equal(0, TempVault.Git(clone, "push", "origin", "main").ExitCode);

      File.WriteAllText(Path.Combine(vault.Root, "local.md"), "local\n");
      var push = await git.PushAsync(Ct);

      Assert.True(push.Pushed);
      Assert.NotNull(push.CheckpointCommit);
      Assert.Equal(string.Empty, vault.Run("status", "--porcelain").Output.Trim());
      Assert.True(File.Exists(Path.Combine(vault.Root, "b.md")));

      var log = vault.RunRemote("log", "--oneline", "main").Output;
      Assert.Contains("Add b.", log);
      Assert.Contains("Checkpoint before push.", log);
    }
    finally
    {
      TempVault.DeleteTree(clone);
    }
  }

  [Fact]
  public async Task Push_names_the_paths_that_conflicted()
  {
    using var vault = new TempVault();
    var (git, _) = await TestServices.CreateAsync(vault, Ct);
    var clone = await DivergeAgainstRemoteAsync(vault, git, "remote\n", Ct);

    try
    {
      var error = await Assert.ThrowsAsync<GitCommandException>(() => git.PushAsync(Ct));
      Assert.Contains("Resolve the conflict", error.Message);
      Assert.Contains("b.md", error.Message);
      Assert.Equal(string.Empty, vault.Run("status", "--porcelain").Output.Trim());
    }
    finally
    {
      TempVault.DeleteTree(clone);
    }
  }

  [Fact]
  public async Task Auto_checkpoint_reports_the_commit_when_the_push_is_blocked()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 0, autoPush: true);
    var (git, store) = await TestServices.CreateAsync(vault, Ct);
    var service = TestServices.Notes(vault.Options, store, git);
    var clone = await DivergeAgainstRemoteAsync(vault, git, "remote-conflict\n", Ct);

    try
    {
      var mutation = await service.AppendAsync("a.md", "appended\n", Ct);

      Assert.True(mutation.Checkpoint.Committed);
      Assert.False(mutation.Checkpoint.Pushed);
      Assert.NotNull(mutation.Checkpoint.Commit);
      Assert.Contains("Resolve the conflict", mutation.Checkpoint.Error);
      Assert.NotEqual(0, vault.Run("rev-parse", "--verify", "MERGE_HEAD").ExitCode);
    }
    finally
    {
      TempVault.DeleteTree(clone);
    }
  }

  /// <summary>
  /// Pushes a remote commit touching b.md, then commits a conflicting b.md locally so the vault is ahead and behind.
  /// </summary>
  private static async Task<string> DivergeAgainstRemoteAsync(TempVault vault, GitRepository git, string remoteContent, CancellationToken cancellationToken)
  {
    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    Assert.NotNull(await git.CommitAsync("Add a.", cancellationToken));
    await git.PushAsync(cancellationToken);

    var clone = CloneWithIdentity(vault);
    File.WriteAllText(Path.Combine(clone, "b.md"), remoteContent);
    Assert.Equal(0, TempVault.Git(clone, "add", "-A").ExitCode);
    Assert.Equal(0, TempVault.Git(clone, "commit", "-m", "Add b.").ExitCode);
    Assert.Equal(0, TempVault.Git(clone, "push", "origin", "main").ExitCode);

    File.WriteAllText(Path.Combine(vault.Root, "b.md"), "local\n");
    Assert.NotNull(await git.CommitAsync("Add b. locally.", cancellationToken));
    return clone;
  }
}
