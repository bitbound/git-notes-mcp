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
  /// Wraps the payload in a warning only when the vault is stuck, so a healthy read keeps its usual shape.
  /// </summary>
  public static string Serialize<T>(T value, VaultSyncState? syncState) =>
    syncState switch
    {
      VaultSyncState.Diverged => JsonSerializer.Serialize(
        new { result = value, syncState = syncState.Value, warning = "The vault has diverged from its remote. This content is stale and nothing can be pushed until git merge is run in the vault." },
        Options),
      VaultSyncState.FetchFailed => JsonSerializer.Serialize(
        new { result = value, syncState = syncState.Value, warning = "The remote could not be reached, so this content may be stale." },
        Options),
      _ => JsonSerializer.Serialize(value, Options)
    };
}
