using Bitbound.GitNotesMcp.Configuration;
using Bitbound.GitNotesMcp.Notes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bitbound.GitNotesMcp.Tests;

public sealed class ZvecSearchBackendTests
{
  [Fact]
  public async Task WarmupAsync_WhenTheCommandIsMissingInAutoMode_RecordsUnavailability()
  {
    var backend = Create(ZvecSearchMode.Auto);

    Assert.True(backend.IsEnabled);

    await backend.WarmupAsync(TestContext.Current.CancellationToken);

    Assert.False(backend.IsEnabled);
    Assert.NotNull(backend.UnavailableReason);
  }

  [Fact]
  public async Task WarmupAsync_WhenTheCommandIsMissingInEnabledMode_KeepsTrying()
  {
    var backend = Create(ZvecSearchMode.Enabled);

    await backend.WarmupAsync(TestContext.Current.CancellationToken);

    Assert.True(backend.IsEnabled);
    Assert.Null(backend.UnavailableReason);
  }

  [Fact]
  public async Task WarmupAsync_WhenZvecIsDisabled_ReportsNoReason()
  {
    var backend = Create(ZvecSearchMode.Disabled);

    await backend.WarmupAsync(TestContext.Current.CancellationToken);

    Assert.False(backend.IsEnabled);
    Assert.Null(backend.UnavailableReason);
  }

  [Fact]
  public void CreateIndexStartInfo_AlwaysIncludesHiddenFlagWithRootLast()
  {
    var root = Path.GetTempPath();

    var startInfo = ZvecSearchBackend.CreateIndexStartInfo("zg.cmd", root);

    Assert.Contains("--hidden=true", startInfo.ArgumentList);
    Assert.Equal(root, startInfo.ArgumentList[^1]);
  }

  private static ZvecSearchBackend Create(ZvecSearchMode mode)
  {
    var options = NotesOptions.From(name => name switch
    {
      "GIT_NOTES_VAULT_PATH" => Path.GetTempPath(),
      "GIT_NOTES_REMOTE_URL" => "https://example.com/notes.git",
      "GIT_NOTES_ZVEC_ENABLED" => mode switch
      {
        ZvecSearchMode.Auto => "auto",
        ZvecSearchMode.Enabled => "true",
        _ => "false"
      },
      "GIT_NOTES_ZVEC_COMMAND" => "/nonexistent/zvec-grep",
      _ => null
    });

    return new ZvecSearchBackend(options, new NotePathResolver(options), NullLogger<ZvecSearchBackend>.Instance);
  }
}
