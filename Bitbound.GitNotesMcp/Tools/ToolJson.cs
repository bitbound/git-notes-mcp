using System.Text.Json;
using System.Text.Json.Serialization;
using Bitbound.GitNotesMcp.Git;

namespace Bitbound.GitNotesMcp.Tools;

internal static class ToolJson
{
  private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
  {
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
  };

  public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

  /// <summary>
  /// Wraps the payload in a warning only when the vault is stuck or a checkpoint failed, so a healthy read keeps its usual shape.
  /// </summary>
  public static string Serialize<T>(T value, VaultSyncState? syncState, string? checkpointError = null) =>
    syncState switch
    {
      VaultSyncState.Diverged => Wrap(
        value,
        syncState.Value,
        checkpointError,
        "The vault has diverged from its remote. This content is stale and nothing can be pushed until git merge is run in the vault."),
      VaultSyncState.DirtyLocal => Wrap(
        value,
        syncState.Value,
        checkpointError,
        "Uncommitted notes in the vault block the fast-forward from its remote. This content is stale. Stash the local changes so reads can catch up, or commit them and push to merge."),
      VaultSyncState.FetchFailed => Wrap(
        value,
        syncState.Value,
        checkpointError,
        "The remote could not be reached, so this content may be stale."),
      _ => checkpointError is null
        ? JsonSerializer.Serialize(value, Options)
        : Wrap(value, syncState, checkpointError, null)
    };

  private static string Wrap<T>(T value, VaultSyncState? syncState, string? checkpointError, string? warning) =>
    JsonSerializer.Serialize(new { result = value, syncState, checkpointError, warning }, Options);
}
