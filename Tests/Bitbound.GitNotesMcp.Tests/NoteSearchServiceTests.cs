using Bitbound.GitNotesMcp.Configuration;
using Bitbound.GitNotesMcp.Notes;
using ModelContextProtocol;

namespace Bitbound.GitNotesMcp.Tests;

public sealed class NoteSearchServiceTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Keyword_search_is_used_when_zvec_is_disabled()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);
    store.Create("a.md", "alpha\n", overwrite: false);

    var options = vault.Options with { ZvecMode = ZvecSearchMode.Disabled };
    var search = TestServices.Search(options, TestServices.Store(options));

    var result = await search.SearchAsync("alpha", folder: null, regex: false, caseSensitive: false, contextLines: 0, limit: 10, offset: 0, includeText: true, backend: SearchBackend.Auto, Ct);

    Assert.Equal("keyword", result.Backend);
    Assert.NotNull(result.Matches);
    Assert.Single(result.Matches.Matches);
    Assert.Null(result.FallbackReason);
  }

  [Fact]
  public async Task Regex_search_stays_on_keyword_when_zvec_is_configured()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);
    store.Create("a.md", "alpha\n", overwrite: false);

    var options = vault.Options with { ZvecMode = ZvecSearchMode.Enabled, ZvecCommand = "/nonexistent/zvec-grep" };
    var search = TestServices.Search(options, TestServices.Store(options));

    var result = await search.SearchAsync("al.ha", folder: null, regex: true, caseSensitive: false, contextLines: 0, limit: 10, offset: 0, includeText: true, backend: SearchBackend.Auto, Ct);

    Assert.Equal("keyword", result.Backend);
    Assert.Null(result.FallbackReason);
  }

  [Fact]
  public async Task Keyword_backend_skips_zvec_when_it_is_enabled()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);
    store.Create("a.md", "alpha\n", overwrite: false);

    var options = vault.Options with { ZvecMode = ZvecSearchMode.Enabled, ZvecCommand = "/nonexistent/zvec-grep" };
    var search = TestServices.Search(options, TestServices.Store(options));

    var result = await search.SearchAsync("alpha", folder: null, regex: false, caseSensitive: false, contextLines: 0, limit: 10, offset: 0, includeText: true, backend: SearchBackend.Keyword, Ct);

    Assert.Equal("keyword", result.Backend);
    Assert.Null(result.FallbackReason);
    Assert.NotNull(result.Matches);
    Assert.Single(result.Matches.Matches);
  }

  [Fact]
  public async Task Zvec_backend_refuses_a_regex_query()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);
    store.Create("a.md", "alpha\n", overwrite: false);

    var options = vault.Options with { ZvecMode = ZvecSearchMode.Enabled, ZvecCommand = "/nonexistent/zvec-grep" };
    var search = TestServices.Search(options, TestServices.Store(options));

    var error = await Assert.ThrowsAsync<McpException>(() =>
      search.SearchAsync("al.ha", folder: null, regex: true, caseSensitive: false, contextLines: 0, limit: 10, offset: 0, includeText: true, backend: SearchBackend.Zvec, Ct));

    Assert.Contains("keyword", error.Message);
  }

  [Fact]
  public async Task Zvec_backend_fails_loudly_when_zvec_is_disabled()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);
    store.Create("a.md", "alpha\n", overwrite: false);

    var options = vault.Options with { ZvecMode = ZvecSearchMode.Disabled };
    var search = TestServices.Search(options, TestServices.Store(options));

    var error = await Assert.ThrowsAsync<McpException>(() =>
      search.SearchAsync("alpha", folder: null, regex: false, caseSensitive: false, contextLines: 0, limit: 10, offset: 0, includeText: true, backend: SearchBackend.Zvec, Ct));

    Assert.Contains("unavailable", error.Message);
  }

  [Fact]
  public async Task Keyword_search_drops_whole_hits_past_the_byte_budget()
  {
    using var vault = new TempVault();
    var options = vault.Options with { ZvecMode = ZvecSearchMode.Disabled, MaxSearchBytes = 4096 };
    var store = TestServices.Store(options);
    var body = string.Join('\n', Enumerable.Range(1, 40).Select(n => $"needle {n} {new string('x', 200)}"));
    store.Create("wide.md", body + "\n", overwrite: false);

    var search = TestServices.Search(options, store);
    var result = await search.SearchAsync("needle", folder: null, regex: false, caseSensitive: false, contextLines: 0, limit: 100, offset: 0, includeText: true, backend: SearchBackend.Auto, Ct);

    Assert.Equal("keyword", result.Backend);
    Assert.True(result.ByteTruncated);
    Assert.NotNull(result.Matches);
    Assert.True(result.Matches.Truncated);
    Assert.NotEmpty(result.Matches.Matches);
    Assert.True(result.Matches.Matches.Count < 40);
  }

  [Fact]
  public async Task Missing_zvec_command_falls_back_to_keyword_search()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);
    store.Create("a.md", "alpha\n", overwrite: false);

    var options = vault.Options with { ZvecMode = ZvecSearchMode.Enabled, ZvecCommand = "/nonexistent/zvec-grep" };
    var search = TestServices.Search(options, TestServices.Store(options));

    var result = await search.SearchAsync("alpha", folder: null, regex: false, caseSensitive: false, contextLines: 0, limit: 10, offset: 0, includeText: true, backend: SearchBackend.Auto, Ct);

    Assert.Equal("keyword", result.Backend);
    Assert.NotNull(result.FallbackReason);
    Assert.NotNull(result.Matches);
    Assert.Single(result.Matches.Matches);
  }

  [Fact]
  public async Task Index_uses_the_management_flag_and_repeats_after_a_failure()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);
    store.Create("a.md", "alpha\n", overwrite: false);

    var log = Path.Combine(Path.GetTempPath(), $"fake-zvec-{Guid.NewGuid():N}.log");
    var command = CreateFakeZvec(log);
    try
    {
      var options = vault.Options with { ZvecMode = ZvecSearchMode.Enabled, ZvecCommand = command };
      var search = TestServices.Search(options, TestServices.Store(options));

      var first = await search.SearchAsync("alpha", folder: null, regex: false, caseSensitive: false, contextLines: 0, limit: 10, offset: 0, includeText: true, backend: SearchBackend.Auto, Ct);
      var second = await search.SearchAsync("alpha", folder: null, regex: false, caseSensitive: false, contextLines: 0, limit: 10, offset: 0, includeText: true, backend: SearchBackend.Auto, Ct);

      Assert.Equal("keyword", first.Backend);
      Assert.NotNull(first.FallbackReason);
      Assert.Contains("exit code 7", first.FallbackReason);
      Assert.Contains("fake index failure", first.FallbackReason);
      Assert.Equal("keyword", second.Backend);

      var invocations = File.ReadAllLines(log);
      Assert.Equal(2, invocations.Length);
      Assert.StartsWith("--index ", invocations[0]);
    }
    finally
    {
      File.Delete(command);
      File.Delete(log);
    }
  }

  private static string CreateFakeZvec(string logPath)
  {
    var path = Path.Combine(Path.GetTempPath(), $"fake-zvec-{Guid.NewGuid():N}{(OperatingSystem.IsWindows() ? ".cmd" : ".sh")}");

    if (OperatingSystem.IsWindows())
    {
      File.WriteAllText(path, $"""
        @echo %* >> "{logPath}"
        @echo fake index failure 1>&2
        @exit /b 7
        """);
      return path;
    }

    File.WriteAllText(path, $"""
      #!/bin/sh
      echo "$@" >> "{logPath}"
      echo fake index failure >&2
      exit 7
      """);
    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    return path;
  }
}
