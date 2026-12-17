using System.Text;
using Bitbound.GitNotesMcp.Configuration;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace Bitbound.GitNotesMcp.Notes;

public sealed class NoteSearchService(
  NoteStore store,
  NotePathResolver resolver,
  ZvecSearchBackend zvec,
  NotesOptions options,
  ILogger<NoteSearchService> logger)
{
  public async Task<SearchPayload> SearchAsync(
    string query,
    string? folder,
    bool regex,
    bool caseSensitive,
    int contextLines,
    int limit,
    int offset,
    bool includeText,
    SearchBackend backend,
    CancellationToken cancellationToken)
  {
    if (string.IsNullOrWhiteSpace(query))
    {
      throw new McpException("query is required.");
    }

    string? glob = null;
    if (folder is not null)
    {
      var full = resolver.ResolveDirectory(folder);
      var relative = Path.GetRelativePath(resolver.Root, full).Replace('\\', '/');
      glob = relative == "." ? "**/*" : $"{relative.TrimEnd('/')}/**";
    }

    if (backend == SearchBackend.Zvec && (regex || caseSensitive))
    {
      throw new McpException("Regex and case-sensitive searches always use keyword search. Pass backend=keyword.");
    }

    if (backend == SearchBackend.Zvec && !zvec.IsEnabled)
    {
      throw new McpException(
        $"zvec-grep search was requested but is unavailable. {zvec.UnavailableReason ?? "Enable it with GIT_NOTES_ZVEC_ENABLED=true and install zvec-grep."}");
    }

    var useZvec = backend == SearchBackend.Zvec
      || (backend == SearchBackend.Auto && zvec.IsEnabled && !regex && !caseSensitive);

    string? fallbackReason = backend == SearchBackend.Auto ? zvec.UnavailableReason : null;

    if (useZvec)
    {
      try
      {
        var text = await zvec.SearchAsync(query, glob, limit, cancellationToken);
        var trimmed = TrimTextToBudget(text, options.MaxSearchBytes, out var textTruncated);

        return new SearchPayload(
          "zvec",
          Text: trimmed,
          ByteTruncated: textTruncated,
          IgnoredParameters: IgnoredByZvec(contextLines, includeText, offset));
      }
      catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
      {
        throw;
      }
      catch (Exception ex)
      {
        if (backend == SearchBackend.Zvec)
        {
          throw new McpException($"zvec-grep search failed. {ex.Message}");
        }

        fallbackReason = ex.Message;
        logger.LogWarning(ex, "zvec-grep search failed. Falling back to keyword search.");
      }
    }

    var matches = store.Search(query, folder, regex, caseSensitive, contextLines, limit, offset, includeText);
    var kept = TrimToBudget(matches, out var byteTruncated);

    return new SearchPayload(
      "keyword",
      Matches: kept,
      FallbackReason: fallbackReason,
      ByteTruncated: byteTruncated);
  }

  private static IReadOnlyList<string> IgnoredByZvec(int contextLines, bool includeText, int offset)
  {
    var ignored = new List<string>();

    if (contextLines != 0)
    {
      ignored.Add("contextLines");
    }

    if (!includeText)
    {
      ignored.Add("includeText");
    }

    if (offset > 0)
    {
      ignored.Add("offset");
    }

    return ignored;
  }

  private static string TrimTextToBudget(string text, int budget, out bool truncated)
  {
    truncated = Encoding.UTF8.GetByteCount(text) > budget;
    if (!truncated)
    {
      return text;
    }

    var builder = new StringBuilder();
    var used = 0;

    foreach (var line in text.Split('\n'))
    {
      var size = Encoding.UTF8.GetByteCount(line) + 1;

      // One oversized line still beats an empty result, so the first line is always kept.
      if (used + size > budget && builder.Length > 0)
      {
        break;
      }

      if (builder.Length > 0)
      {
        builder.Append('\n');
      }

      builder.Append(line);
      used += size;
    }

    return builder.ToString();
  }

  private SearchResponse TrimToBudget(SearchResponse response, out bool truncated)
  {
    var kept = new List<SearchHit>();
    var used = 0;
    truncated = false;

    foreach (var hit in response.Matches)
    {
      var size = Encoding.UTF8.GetByteCount(hit.Match);
      foreach (var line in hit.ContextBefore)
      {
        size += Encoding.UTF8.GetByteCount(line.Text);
      }

      foreach (var line in hit.ContextAfter)
      {
        size += Encoding.UTF8.GetByteCount(line.Text);
      }

      // One oversized hit still beats an empty result, so the first hit is always kept.
      if (kept.Count > 0 && used + size > options.MaxSearchBytes)
      {
        truncated = true;
        break;
      }

      kept.Add(hit);
      used += size;
    }

    return new SearchResponse(kept, response.Truncated || truncated);
  }
}
