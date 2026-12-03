using System.ComponentModel;
using Bitbound.GitNotesMcp.Configuration;
using Bitbound.GitNotesMcp.Git;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Bitbound.GitNotesMcp.Tools;

[McpServerToolType]
public sealed class GitReadTools(NotesOptions options, GitRepository git, CheckpointScheduler scheduler)
{
  [McpServerTool(Name = "git_status", ReadOnly = true, OpenWorld = false, Title = "Git status")]
  [Description("Show the current branch, last commit, dirty file count, ahead and behind counts, uncommitted line changes, and the sync state against the remote. A Diverged syncState means local commits cannot be pushed until git merge is run in the vault.")]
  public async Task<string> GitStatus(CancellationToken cancellationToken = default)
  {
    try
    {
      var status = await git.GetStatusAsync(cancellationToken);
      return ToolJson.Serialize(new
      {
        Repository = status with { LastCheckpointError = scheduler.LastCheckpointError },
        AutoCommit = options.AutoCommit,
        AutoCommitThreshold = options.AutoCommitThreshold,
        AutoFlushSeconds = options.AutoFlushSeconds,
        AutoPush = options.AutoPush,
        ReadOnly = options.ReadOnly
      });
    }
    catch (GitCommandException ex)
    {
      throw new McpException(ex.Message);
    }
  }
}
