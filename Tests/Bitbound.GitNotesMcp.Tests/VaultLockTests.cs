using Bitbound.GitNotesMcp.Git;
using Bitbound.GitNotesMcp.Notes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bitbound.GitNotesMcp.Tests;

public sealed class VaultLockTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task TryAcquireAsync_WhenAnotherHandleHolds_ReturnsFalse()
  {
    using var vault = new TempVault();
    await TestServices.CreateAsync(vault, Ct);
    var first = TestServices.Lock(vault.Options);
    var second = TestServices.Lock(vault.Options);

    await using (await first.AcquireAsync(Ct))
    {
      Assert.False(await second.TryAcquireAsync(Ct));
    }

    Assert.True(await second.TryAcquireAsync(Ct));
    await second.ReleaseAsync();
  }

  [Fact]
  public async Task AcquireAsync_AfterDisposal_Succeeds()
  {
    using var vault = new TempVault();
    await TestServices.CreateAsync(vault, Ct);
    var first = TestServices.Lock(vault.Options);
    var second = TestServices.Lock(vault.Options);

    await using (await first.AcquireAsync(Ct))
    {
    }

    await using (await second.AcquireAsync(Ct))
    {
    }
  }

  [Fact]
  public async Task AcquireAsync_Reentrant_InProcess()
  {
    using var vault = new TempVault();
    await TestServices.CreateAsync(vault, Ct);
    var first = TestServices.Lock(vault.Options);
    var second = TestServices.Lock(vault.Options);

    await using (await first.AcquireAsync(Ct))
    {
      await using (await first.AcquireAsync(Ct))
      {
      }

      Assert.False(await second.TryAcquireAsync(Ct));
    }
  }

  [Fact]
  public async Task AppendAsync_WhenLockHeldByAnotherProcess_WriteLandsAndCheckpointReportsLockError()
  {
    using var vault = new TempVault(autoCommit: true, threshold: 0);
    var options = vault.Options with { GitTimeoutSeconds = 1 };
    var git = TestServices.Git(options);
    await git.InitializeAsync(Ct);
    var store = TestServices.Store(options);
    var serviceLock = TestServices.Lock(options);
    var scheduler = new CheckpointScheduler(git, serviceLock, options, NullLogger<CheckpointScheduler>.Instance);
    var service = new NoteService(store, scheduler, serviceLock);
    var otherLock = TestServices.Lock(options);

    await using (await otherLock.AcquireAsync(Ct))
    {
      var result = await service.AppendAsync("a.md", "hello\n", Ct);

      Assert.True(File.Exists(Path.Combine(vault.Root, "a.md")));
      Assert.Contains("lock", result.Checkpoint.Error);
    }
  }
}