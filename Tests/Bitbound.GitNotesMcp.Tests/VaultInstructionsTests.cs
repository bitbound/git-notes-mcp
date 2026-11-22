using System.Text;
using Bitbound.GitNotesMcp.Notes;

namespace Bitbound.GitNotesMcp.Tests;

public sealed class VaultInstructionsTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Get_absent_returns_missing_marker()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);

    var result = store.GetInstructions();

    Assert.False(result.Exists);
    Assert.Equal("INSTRUCTIONS.md", result.Path);
    Assert.Equal(string.Empty, result.Content);
    Assert.Null(result.Hash);
    Assert.Equal(0, result.SizeBytes);
  }

  [Fact]
  public async Task Set_then_get_roundtrip()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);

    var set = store.SetInstructions("layout rules");

    Assert.True(set.Exists);
    Assert.Equal("layout rules", set.Content);
    Assert.Equal(Encoding.UTF8.GetByteCount("layout rules"), set.SizeBytes);
    Assert.NotNull(set.Hash);
    Assert.True(File.Exists(Path.Combine(vault.Root, "INSTRUCTIONS.md")));

    var read = store.GetInstructions();
    Assert.True(read.Exists);
    Assert.Equal("layout rules", read.Content);
    Assert.Equal(set.Hash, read.Hash);
  }

  [Fact]
  public async Task Set_overwrites_existing_instructions()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);

    store.SetInstructions("first");
    var set = store.SetInstructions("second");

    Assert.True(set.Exists);
    Assert.Equal("second", set.Content);
    Assert.Equal("second", store.GetInstructions().Content);
  }

  [Fact]
  public async Task Set_empty_clears_instructions_file()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);

    store.SetInstructions("layout rules");
    var cleared = store.SetInstructions("");

    Assert.False(cleared.Exists);
    Assert.Equal(string.Empty, cleared.Content);
    Assert.False(File.Exists(Path.Combine(vault.Root, "INSTRUCTIONS.md")));

    var read = store.GetInstructions();
    Assert.False(read.Exists);
    Assert.Null(read.Hash);
  }

  [Fact]
  public async Task List_excludes_root_instructions_file()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);

    store.Create("root-note.md", "# Root\n", overwrite: false);
    store.Create("notes/first.md", "# First\n", overwrite: false);
    store.Create("notes/INSTRUCTIONS.md", "subfolder note\n", overwrite: false);
    store.SetInstructions("layout rules");

    var recursive = store.List(null, recursive: true, limit: 100).Select(summary => summary.Path).ToArray();
    Assert.Contains("notes/first.md", recursive);
    Assert.Contains("notes/INSTRUCTIONS.md", recursive);
    Assert.DoesNotContain("INSTRUCTIONS.md", recursive);

    var nonRecursive = store.List(null, recursive: false, limit: 100).Select(summary => summary.Path).ToArray();
    Assert.Contains("root-note.md", nonRecursive);
    Assert.DoesNotContain("INSTRUCTIONS.md", nonRecursive);
  }

  [Fact]
  public async Task Search_excludes_root_instructions_file()
  {
    using var vault = new TempVault();
    var (_, store) = await TestServices.CreateAsync(vault, Ct);

    store.SetInstructions("unique marker qk-delta 7");
    store.Create("notes/target.md", "unique marker qk-delta 7\n", overwrite: false);
    store.Create("notes/INSTRUCTIONS.md", "unique marker qk-delta 7\n", overwrite: false);

    var paths = store.Search("unique marker qk-delta 7", folder: null, regex: false, caseSensitive: false, contextLines: 1, limit: 20)
      .Matches
      .Select(hit => hit.Path)
      .ToArray();

    Assert.Contains("notes/target.md", paths);
    Assert.Contains("notes/INSTRUCTIONS.md", paths);
    Assert.DoesNotContain("INSTRUCTIONS.md", paths);
  }
}
