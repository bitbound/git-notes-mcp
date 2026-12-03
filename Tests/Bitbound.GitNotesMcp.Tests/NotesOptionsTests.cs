using Bitbound.GitNotesMcp.Configuration;

namespace Bitbound.GitNotesMcp.Tests;

public sealed class NotesOptionsTests
{
  [Fact]
  public void Missing_vault_path_is_rejected()
  {
    var error = Assert.Throws<NotesConfigurationException>(() =>
      NotesOptions.From(name => name == "GIT_NOTES_REMOTE_URL" ? "https://example.com/notes.git" : null));

    Assert.Contains("GIT_NOTES_VAULT_PATH", error.Message);
  }

  [Fact]
  public void Relative_vault_path_is_rejected()
  {
    var error = Assert.Throws<NotesConfigurationException>(() =>
      NotesOptions.From(name => name switch
      {
        "GIT_NOTES_VAULT_PATH" => "notes",
        "GIT_NOTES_REMOTE_URL" => "https://example.com/notes.git",
        _ => null
      }));

    Assert.Contains("absolute", error.Message);
  }

  [Fact]
  public void Auto_push_enables_auto_commit_and_applies_defaults()
  {
    var path = Path.Combine(Path.GetTempPath(), "notes");

    var options = NotesOptions.From(name => name switch
    {
      "GIT_NOTES_VAULT_PATH" => path,
      "GIT_NOTES_REMOTE_URL" => "https://example.com/notes.git",
      "GIT_NOTES_AUTO_PUSH" => "true",
      _ => null
    });

    Assert.True(options.AutoPush);
    Assert.True(options.AutoCommit);
    Assert.Equal(100, options.AutoCommitThreshold);
    Assert.Equal("main", options.Branch);
    Assert.Equal("origin", options.RemoteName);
    Assert.Equal("Automatic checkpoint.", options.AutoCommitMessage);
    Assert.False(options.ReadOnly);
    Assert.True(options.SyncOnStart);
    Assert.True(options.SyncBeforeRead);
    Assert.Equal(60, options.SyncMinSeconds);
  }

  [Fact]
  public void Invalid_threshold_is_rejected()
  {
    var path = Path.Combine(Path.GetTempPath(), "notes");

    var error = Assert.Throws<NotesConfigurationException>(() =>
      NotesOptions.From(name => name switch
      {
        "GIT_NOTES_VAULT_PATH" => path,
        "GIT_NOTES_REMOTE_URL" => "https://example.com/notes.git",
        "GIT_NOTES_AUTO_COMMIT_THRESHOLD" => "many",
        _ => null
      }));

    Assert.Contains("GIT_NOTES_AUTO_COMMIT_THRESHOLD", error.Message);
  }

  [Fact]
  public void From_WhenZvecIsUnset_DefaultsToAutoAndTheZgCommand()
  {
    var options = ParseZvec(null, null);

    Assert.Equal(ZvecSearchMode.Auto, options.ZvecMode);
    Assert.Equal("zg", options.ZvecCommand);
  }

  [Fact]
  public void From_WhenZvecEnabledIsFalse_DisablesZvecSearch()
  {
    var options = ParseZvec("false", null);

    Assert.Equal(ZvecSearchMode.Disabled, options.ZvecMode);
  }

  [Fact]
  public void From_WhenZvecEnabledIsTrue_RequiresZvecSearch()
  {
    var options = ParseZvec("true", null);

    Assert.Equal(ZvecSearchMode.Enabled, options.ZvecMode);
  }

  [Fact]
  public void From_WhenZvecCommandIsSet_UsesThatCommand()
  {
    var options = ParseZvec("auto", @"C:\tools\zg.cmd");

    Assert.Equal(ZvecSearchMode.Auto, options.ZvecMode);
    Assert.Equal(@"C:\tools\zg.cmd", options.ZvecCommand);
  }

  [Fact]
  public void From_WhenZvecEnabledIsUnrecognized_Throws()
  {
    var error = Assert.Throws<NotesConfigurationException>(() => ParseZvec("maybe", null));

    Assert.Contains("GIT_NOTES_ZVEC_ENABLED", error.Message);
  }

  [Fact]
  public void From_WhenAutoFlushUnset_DefaultsTo30()
  {
    Assert.Equal(30, ParseFlush(null).AutoFlushSeconds);
  }

  [Fact]
  public void From_WhenAutoFlushSet_UsesThatValue()
  {
    Assert.Equal(10, ParseFlush("10").AutoFlushSeconds);
  }

  [Fact]
  public void From_WhenAutoFlushZero_DisablesDeferral()
  {
    Assert.Equal(0, ParseFlush("0").AutoFlushSeconds);
  }

  [Theory]
  [InlineData("-1")]
  [InlineData("3601")]
  [InlineData("many")]
  public void From_WhenAutoFlushOutOfRange_Throws(string value)
  {
    var error = Assert.Throws<NotesConfigurationException>(() => ParseFlush(value));
    Assert.Contains("GIT_NOTES_AUTO_FLUSH_SECONDS", error.Message);
  }

  private static NotesOptions ParseFlush(string? value) =>
    NotesOptions.From(name => name switch
    {
      "GIT_NOTES_VAULT_PATH" => Path.Combine(Path.GetTempPath(), "notes"),
      "GIT_NOTES_REMOTE_URL" => "https://example.com/notes.git",
      "GIT_NOTES_AUTO_FLUSH_SECONDS" => value,
      _ => null
    });

  private static NotesOptions ParseZvec(string? enabled, string? command) =>
    NotesOptions.From(name => name switch
    {
      "GIT_NOTES_VAULT_PATH" => Path.Combine(Path.GetTempPath(), "notes"),
      "GIT_NOTES_REMOTE_URL" => "https://example.com/notes.git",
      "GIT_NOTES_ZVEC_ENABLED" => enabled,
      "GIT_NOTES_ZVEC_COMMAND" => command,
      _ => null
    });
}
