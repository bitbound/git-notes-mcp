using System.ComponentModel;
using Bitbound.GitNotesMcp.Git;
using Bitbound.GitNotesMcp.Notes;
using ModelContextProtocol.Server;

namespace Bitbound.GitNotesMcp.Tools;

[McpServerToolType]
public sealed class VaultInstructionsReadTools(NoteStore store, VaultSyncService sync, CheckpointScheduler scheduler)
{
  [McpServerTool(Name = "get_vault_instructions", ReadOnly = true, OpenWorld = false, Title = "Get vault instructions")]
  [Description("Read the vault's instructions file, INSTRUCTIONS.md at the vault root, which carries the layout and design-summary rules agents must follow before writing notes. Returns exists=false when the file is absent.")]
  public async Task<string> GetVaultInstructions(CancellationToken cancellationToken = default)
  {
    var state = await sync.SyncBeforeReadAsync(cancellationToken);
    return ToolJson.Serialize(store.GetInstructions(), state, scheduler.LastCheckpointError);
  }
}
