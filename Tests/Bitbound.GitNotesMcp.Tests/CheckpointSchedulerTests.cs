using Bitbound.GitNotesMcp.Configuration;
using Bitbound.GitNotesMcp.Git;
using Bitbound.GitNotesMcp.Notes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bitbound.GitNotesMcp.Tests;

public sealed class CheckpointSchedulerTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task CheckpointAsync_FirstWrite_FlushesInline()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 0);
    var (scheduler, _, _, _, _) = await CreateAsync(vault);
    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");

    var result = await scheduler.CheckpointAsync(Ct);

    Assert.True(result.Committed);
    Assert.False(result.Deferred);
    Assert.False(scheduler.HasPending);
  }

  [Fact]
  public async Task CheckpointAsync_SecondWriteInsideWindow_Defers()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 0);
    var (scheduler, _, _, _, clock) = await CreateAsync(vault);
    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    await scheduler.CheckpointAsync(Ct);

    clock.UtcNow = clock.UtcNow.AddSeconds(5);
    File.WriteAllText(Path.Combine(vault.Root, "b.md"), "b\n");
    var result = await scheduler.CheckpointAsync(Ct);

    Assert.True(result.Deferred);
    Assert.True(scheduler.HasPending);
    Assert.Contains("b.md", vault.Run("status", "--porcelain").Output);
  }

  [Fact]
  public async Task TickAsync_AfterWindow_FlushesPending()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 0);
    var (scheduler, _, _, _, clock) = await CreateAsync(vault);
    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    await scheduler.CheckpointAsync(Ct);
    clock.UtcNow = clock.UtcNow.AddSeconds(5);
    File.WriteAllText(Path.Combine(vault.Root, "b.md"), "b\n");
    await scheduler.CheckpointAsync(Ct);
    Assert.True(scheduler.HasPending);

    clock.UtcNow = clock.UtcNow.AddSeconds(30);
    await scheduler.TickAsync(Ct);

    Assert.False(scheduler.HasPending);
    Assert.DoesNotContain("b.md", vault.Run("status", "--porcelain").Output);
  }

  [Fact]
  public async Task FlushAsync_WithPending_CommitsAndClearsPending()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 0);
    var (scheduler, _, _, _, clock) = await CreateAsync(vault);
    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    await scheduler.CheckpointAsync(Ct);
    clock.UtcNow = clock.UtcNow.AddSeconds(5);
    File.WriteAllText(Path.Combine(vault.Root, "b.md"), "b\n");
    await scheduler.CheckpointAsync(Ct);

    var result = await scheduler.FlushAsync(Ct);

    Assert.True(result.Committed);
    Assert.False(scheduler.HasPending);
  }

  [Fact]
  public async Task CheckpointAsync_WhenAutoFlushSecondsZero_NeverDefers()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 0);
    var (scheduler, _, _, _, _) = await CreateAsync(vault, autoFlushSeconds: 0);
    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    var first = await scheduler.CheckpointAsync(Ct);
    File.WriteAllText(Path.Combine(vault.Root, "b.md"), "b\n");
    var second = await scheduler.CheckpointAsync(Ct);

    Assert.False(first.Deferred);
    Assert.False(second.Deferred);
    Assert.True(first.Committed);
    Assert.True(second.Committed);
    Assert.False(scheduler.HasPending);
  }

  [Fact]
  public async Task CheckpointAsync_WhenAutoCommitDisabled_ReturnsNone()
  {
    using var vault = new TempVault();
    var (scheduler, _, _, _, _) = await CreateAsync(vault, autoCommit: false);
    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");

    var result = await scheduler.CheckpointAsync(Ct);

    Assert.False(result.Attempted);
    Assert.False(scheduler.HasPending);
  }

  [Fact]
  public async Task FlushAsync_WhenLockHeld_RecordsErrorThenClearsOnSuccess()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 0);
    var (scheduler, _, _, _, _) = await CreateAsync(vault, gitTimeoutSeconds: 1);
    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    var otherLock = TestServices.Lock(vault.Options with { GitTimeoutSeconds = 1 });

    await using (await otherLock.AcquireAsync(Ct))
    {
      var failed = await scheduler.FlushAsync(Ct);
      Assert.Contains("lock", failed.Error);
      Assert.Equal(failed.Error, scheduler.LastCheckpointError);
    }

    var ok = await scheduler.FlushAsync(Ct);

    Assert.True(ok.Committed);
    Assert.Null(scheduler.LastCheckpointError);
  }

  [Fact]
  public async Task TickAsync_AfterTheRetryWindow_RetriesTheFailedPush()
  {
    using var vault = new TempVault(autoPush: true, threshold: 0);
    var (scheduler, _, git, _, clock) = await CreateAsync(vault, gitTimeoutSeconds: 1);

    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    Assert.NotNull(await git.CommitAsync("Add a.", Ct));
    await git.PushAsync(Ct);

    File.WriteAllText(Path.Combine(vault.Root, "b.md"), "b\n");
    var otherLock = TestServices.Lock(vault.Options with { GitTimeoutSeconds = 1 });
    await using (await otherLock.AcquireAsync(Ct))
    {
      var failed = await scheduler.FlushAsync(Ct);
      Assert.Contains("lock", failed.Error);
    }

    Assert.NotNull(scheduler.LastCheckpointError);

    await scheduler.TickAsync(Ct);
    Assert.NotNull(scheduler.LastCheckpointError);

    clock.UtcNow = clock.UtcNow.AddSeconds(vault.Options.AutoPushRetrySeconds + 1);
    await scheduler.TickAsync(Ct);

    Assert.Null(scheduler.LastCheckpointError);
    Assert.Contains("b.md", vault.RunRemote("ls-tree", "--name-only", "main").Output);
  }

  [Fact]
  public async Task FlushAsync_WithNothingToCommit_StillPushesUnpushedCommits()
  {
    using var vault = new TempVault(autoPush: true, threshold: 0);
    var (scheduler, _, git, _, _) = await CreateAsync(vault, gitTimeoutSeconds: 1);

    File.WriteAllText(Path.Combine(vault.Root, "a.md"), "a\n");
    Assert.NotNull(await git.CommitAsync("Add a.", Ct));

    var result = await scheduler.FlushAsync(force: true, Ct);

    Assert.True(result.Pushed);
    Assert.Contains("Add a.", vault.RunRemote("log", "--oneline", "main").Output);
  }

  [Fact]
  public async Task FlushAsync_Force_IgnoresThreshold_WhileAutoPathsRespectIt()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 1000);
    var (scheduler, _, _, _, _) = await CreateAsync(vault, threshold: 1000);
    File.WriteAllText(Path.Combine(vault.Root, "small.md"), "tiny\n");

    var auto = await scheduler.CheckpointAsync(Ct);
    Assert.False(auto.Attempted);
    Assert.Contains("small.md", vault.Run("status", "--porcelain").Output);

    var forced = await scheduler.FlushAsync(force: true, Ct);

    Assert.True(forced.Committed);
    Assert.DoesNotContain("small.md", vault.Run("status", "--porcelain").Output);
  }

  private static async Task<(CheckpointScheduler Scheduler, VaultLock Lock, GitRepository Git, NoteStore Store, ManualTimeProvider Clock)> CreateAsync(
    TempVault vault,
    int autoFlushSeconds = 30,
    int gitTimeoutSeconds = 60,
    bool autoCommit = true,
    int threshold = 0)
  {
    var options = vault.Options with
    {
      AutoCommit = autoCommit,
      AutoCommitThreshold = threshold,
      AutoFlushSeconds = autoFlushSeconds,
      GitTimeoutSeconds = gitTimeoutSeconds
    };

    var git = TestServices.Git(options);
    await git.InitializeAsync(Ct);
    var vaultLock = TestServices.Lock(options);
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
    var scheduler = new CheckpointScheduler(git, vaultLock, options, NullLogger<CheckpointScheduler>.Instance, clock);
    return (scheduler, vaultLock, git, TestServices.Store(options), clock);
  }

  private sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
  {
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => UtcNow;
  }
}