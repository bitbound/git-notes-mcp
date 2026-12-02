namespace Bitbound.GitNotesMcp.Configuration;

/// <summary>
/// How natural-language search decides to use zvec-grep.
/// </summary>
public enum ZvecSearchMode
{
  /// <summary>Use zvec-grep when the command resolves, otherwise stay on keyword search.</summary>
  Auto,

  /// <summary>Always attempt zvec-grep and report every failure on each search.</summary>
  Enabled,

  /// <summary>Never attempt zvec-grep.</summary>
  Disabled
}
