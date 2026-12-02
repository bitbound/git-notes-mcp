using Bitbound.GitNotesMcp.Notes;

namespace Bitbound.GitNotesMcp.Tests;

public sealed class ZvecCommandResolverTests : IDisposable
{
  private readonly List<string> _tempDirectories = [];

  public void Dispose()
  {
    foreach (var directory in _tempDirectories)
    {
      Directory.Delete(directory, recursive: true);
    }
  }

  [Fact]
  public void Resolve_WhenWindowsSeesAnExtensionlessNpmShim_PicksTheCmdSibling()
  {
    var directory = CreateDirectory();
    File.WriteAllText(Path.Combine(directory, "zg"), "#!/bin/sh");
    File.WriteAllText(Path.Combine(directory, "zg.cmd"), "@echo off");

    var resolved = ZvecCommandResolver.Resolve("zg", directory, windows: true);

    Assert.Equal(Path.Combine(directory, "zg.cmd"), resolved);
  }

  [Fact]
  public void Resolve_WhenWindowsFindsOnlyAnExtensionlessShim_ReturnsNull()
  {
    var directory = CreateDirectory();
    File.WriteAllText(Path.Combine(directory, "zg"), "#!/bin/sh");

    Assert.Null(ZvecCommandResolver.Resolve("zg", directory, windows: true));
  }

  [Fact]
  public void Resolve_WhenUnixFindsAnExecutableBareName_ReturnsIt()
  {
    var directory = CreateDirectory();
    var file = Path.Combine(directory, "zg");
    WriteFile(file, "#!/bin/sh", executable: true);

    Assert.Equal(file, ZvecCommandResolver.Resolve("zg", directory, windows: false));
  }

  [Fact]
  public void Resolve_WhenUnixCandidateLacksTheExecuteBit_ReturnsNull()
  {
    Assert.SkipWhen(!OperatingSystem.IsLinux(), "The execute bit is a POSIX concept.");
    var directory = CreateDirectory();
    var file = Path.Combine(directory, "zg");
    WriteFile(file, "#!/bin/sh", executable: false);

    Assert.Null(ZvecCommandResolver.Resolve("zg", directory, windows: false));
  }

  [Fact]
  public void Resolve_WhenCommandIsAnExistingPath_ReturnsItWithoutSearchingPath()
  {
    var directory = CreateDirectory();
    var file = Path.Combine(directory, "zg.cmd");
    File.WriteAllText(file, "@echo off");

    Assert.Equal(file, ZvecCommandResolver.Resolve(file, path: null, windows: true));
  }

  [Fact]
  public void Resolve_WhenCommandIsAbsentFromPath_ReturnsNull()
  {
    Assert.Null(ZvecCommandResolver.Resolve("zg-not-installed", CreateDirectory(), windows: true));
  }

  [Fact]
  public void Resolve_WhenCommandIsBlank_ReturnsNull()
  {
    Assert.Null(ZvecCommandResolver.Resolve("  ", CreateDirectory(), windows: true));
  }

  private static void WriteFile(string path, string content, bool executable)
  {
    File.WriteAllText(path, content);
    if (!OperatingSystem.IsWindows())
    {
      var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
      if (executable)
      {
        mode |= UnixFileMode.UserExecute;
      }

      File.SetUnixFileMode(path, mode);
    }
  }

  private string CreateDirectory()
  {
    var directory = Directory.CreateTempSubdirectory("zg-resolver-").FullName;
    _tempDirectories.Add(directory);
    return directory;
  }
}
