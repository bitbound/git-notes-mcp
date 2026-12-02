namespace Bitbound.GitNotesMcp.Notes;

/// <summary>
/// Locates the launchable executable behind a configured command name.
/// </summary>
public static class ZvecCommandResolver
{
  private static readonly string[] WindowsExtensions = [".exe", ".com", ".cmd", ".bat"];

  public static string? Resolve(string command, string? path, bool windows)
  {
    if (string.IsNullOrWhiteSpace(command))
    {
      return null;
    }

    if (command.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
    {
      var explicitPath = Path.GetFullPath(command);
      return IsLaunchable(explicitPath, windows) ? explicitPath : null;
    }

    if (path is null)
    {
      return null;
    }

    foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
      foreach (var candidate in Candidates(command, windows))
      {
        var full = Path.Combine(directory, candidate);
        if (IsLaunchable(full, windows))
        {
          return full;
        }
      }
    }

    return null;
  }

  private static IEnumerable<string> Candidates(string command, bool windows)
  {
    if (!windows)
    {
      yield return command;
      yield break;
    }

    // An extensionless npm shim is a POSIX shell script that CreateProcess accepts and then fails to run, so the bare name is never a candidate on Windows.
    if (Path.HasExtension(command))
    {
      yield return command;
      yield break;
    }

    foreach (var extension in WindowsExtensions)
    {
      yield return command + extension;
    }
  }

  private static bool IsExecutableOnUnix(string candidate)
  {
    if (OperatingSystem.IsWindows())
    {
      return true;
    }

    var mode = File.GetUnixFileMode(candidate);
    return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
  }

  private static bool IsLaunchable(string candidate, bool windows)
  {
    if (Directory.Exists(candidate) || !File.Exists(candidate))
    {
      return false;
    }

    if (windows)
    {
      return WindowsExtensions.Contains(Path.GetExtension(candidate), StringComparer.OrdinalIgnoreCase);
    }

    return IsExecutableOnUnix(candidate);
  }
}
