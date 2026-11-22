using System.ComponentModel;
using Bitbound.GitNotesMcp.Notes;
using ModelContextProtocol.Server;

namespace Bitbound.GitNotesMcp.Tools;

[McpServerToolType]
public sealed class VaultInstructionsWriteTools(NoteService service)
{
  [McpServerTool(Name = "set_vault_instructions", Destructive = true, OpenWorld = false, Title = "Set vault instructions")]
  [Description("Create or replace the vault's instructions file, INSTRUCTIONS.md at the vault root. Pass empty content to clear the file. The change is committed and pushed like any other note mutation.")]
  public async Task<string> SetVaultInstructions(
    [Description("Full markdown content of the instructions file. Pass empty content to clear it.")]
    string content,
    CancellationToken cancellationToken = default) =>
    ToolJson.Serialize(await service.SetInstructionsAsync(content, cancellationToken));
}
