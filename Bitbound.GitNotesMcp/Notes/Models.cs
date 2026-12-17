using Bitbound.GitNotesMcp.Git;

namespace Bitbound.GitNotesMcp.Notes;

public sealed record NoteSummary(string Path, long SizeBytes, DateTimeOffset ModifiedUtc);

public sealed record NoteContent(
  string Path,
  string Content,
  int StartLine,
  int EndLine,
  int TotalLines,
  string Hash,
  long SizeBytes);

public sealed record NoteWriteResult(string Path, string Hash, long SizeBytes);

public sealed record NoteEditResult(string Path, int Replacements, string Hash);

public sealed record NoteDeleteResult(string Path);

public sealed record NoteMoveResult(string From, string To);

public sealed record VaultInstructionsContent(string Path, bool Exists, string Content, string? Hash, long SizeBytes);

public sealed record SearchHit(
  string Path,
  int Line,
  int Column,
  string Match,
  IReadOnlyList<ContextLine> ContextBefore,
  IReadOnlyList<ContextLine> ContextAfter,
  string Hash);

public sealed record ContextLine(int Line, string Text);

public sealed record SearchResponse(IReadOnlyList<SearchHit> Matches, bool Truncated);

public sealed record SearchPayload(
  string Backend,
  SearchResponse? Matches = null,
  string? Text = null,
  string? FallbackReason = null,
  bool ByteTruncated = false,
  IReadOnlyList<string>? IgnoredParameters = null);

public sealed record MutationResult<T>(T Value, CheckpointResult Checkpoint);
