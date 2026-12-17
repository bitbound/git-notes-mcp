using System.ComponentModel;
using Bitbound.GitNotesMcp.Git;
using Bitbound.GitNotesMcp.Notes;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Bitbound.GitNotesMcp.Tools;

[McpServerToolType]
public sealed class NotesReadTools(NoteStore store, NoteSearchService search, VaultSyncService sync, CheckpointScheduler scheduler)
{
  [McpServerTool(Name = "list_notes", ReadOnly = true, OpenWorld = false, Title = "List notes")]
  [Description("List markdown notes with their vault-relative paths, sizes, and modified times.")]
  public async Task<string> ListNotes(
    [Description("Optional folder to list, relative to the vault root.")]
    string? folder = null,
    [Description("Include notes in subfolders.")]
    bool recursive = true,
    [Description("Maximum number of notes to return, from 1 to 1000.")]
    int limit = 200,
    CancellationToken cancellationToken = default)
  {
    var state = await sync.SyncBeforeReadAsync(cancellationToken);
    return ToolJson.Serialize(store.List(folder, recursive, limit), state, scheduler.LastCheckpointError);
  }

  [McpServerTool(Name = "read_note", ReadOnly = true, OpenWorld = false, Title = "Read note")]
  [Description("Read a markdown note by its vault-relative path. Optionally return a single heading section, or a line range. Omitting limit returns a bounded window rather than the whole file, so compare endLine to totalLines and page with offset and limit.")]
  public async Task<string> ReadNote(
    [Description("Vault-relative path to a .md or .markdown file.")]
    string path,
    [Description("Optional heading text. Returns that heading and its content up to the next heading of the same or higher level.")]
    string? heading = null,
    [Description("Optional 1-based first line to return when heading is not set.")]
    int? offset = null,
    [Description("Optional number of lines to return when heading is not set.")]
    int? limit = null,
    CancellationToken cancellationToken = default)
  {
    var state = await sync.SyncBeforeReadAsync(cancellationToken);
    return ToolJson.Serialize(store.Read(path, heading, offset, limit), state, scheduler.LastCheckpointError);
  }

  [McpServerTool(Name = "search_notes", ReadOnly = true, OpenWorld = false, Title = "Search notes")]
  [Description("Search markdown notes by text or regular expression. Keyword results carry vault-relative paths with line numbers, the matching line, numbered context lines, and a content hash. Pass that hash to edit_note as expectedHash to edit a note from search results without reading it whole. The zvec backend returns free text with no hashes, so the no-read edit path needs backend=keyword. When zvec-grep is enabled, plain text queries use it and the result reports backend zvec.")]
  public async Task<string> SearchNotes(
    [Description("Text or regular expression to find.")]
    string query,
    [Description("Optional folder to search under, relative to the vault root.")]
    string? folder = null,
    [Description("Treat query as a regular expression. Regex searches use keyword search, so backend=zvec is refused.")]
    bool regex = false,
    [Description("Match case exactly. Case-sensitive searches use keyword search, so backend=zvec is refused.")]
    bool caseSensitive = false,
    [Description("Lines of context before and after each match, from 0 to 10. Applies to keyword search only.")]
    int contextLines = 1,
    [Description("Maximum number of matches, from 1 to 100. The zvec backend caps at 50.")]
    int limit = 20,
    [Description("Matches to skip before returning results, for paging a truncated search. Applies to keyword search only.")]
    int offset = 0,
    [Description("Return the matched line and its context lines. Set false to get only path, line, column, and hash. Applies to keyword search only.")]
    bool includeText = true,
    [Description("Search backend: auto, keyword, or zvec. Auto uses zvec-grep for plain text queries when it is enabled.")]
    string backend = "auto",
    CancellationToken cancellationToken = default)
  {
    var state = await sync.SyncBeforeReadAsync(cancellationToken);
    return ToolJson.Serialize(
      await search.SearchAsync(
        query,
        folder,
        regex,
        caseSensitive,
        contextLines,
        limit,
        offset,
        includeText,
        ParseBackend(backend),
        cancellationToken),
      state,
      scheduler.LastCheckpointError);
  }

  private static SearchBackend ParseBackend(string value) =>
    value.Trim().ToLowerInvariant() switch
    {
      "auto" => SearchBackend.Auto,
      "keyword" => SearchBackend.Keyword,
      "zvec" => SearchBackend.Zvec,
      _ => throw new McpException("backend must be auto, keyword, or zvec.")
    };
}
