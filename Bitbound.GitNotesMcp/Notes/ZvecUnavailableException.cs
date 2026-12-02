namespace Bitbound.GitNotesMcp.Notes;

/// <summary>
/// Raised when the configured zvec-grep command cannot be launched at all, which is permanent for the process.
/// </summary>
public sealed class ZvecUnavailableException(string message) : Exception(message);
