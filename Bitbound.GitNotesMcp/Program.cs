using Bitbound.GitNotesMcp.Configuration;
using Bitbound.GitNotesMcp.Git;
using Bitbound.GitNotesMcp.Notes;
using Bitbound.GitNotesMcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

NotesOptions options;
try
{
  options = NotesOptions.FromEnvironment();
}
catch (NotesConfigurationException ex)
{
  Console.Error.WriteLine(ex.Message);
  return 1;
}

var builder = Host.CreateApplicationBuilder(args);

// MCP stdio servers must send only JSON-RPC messages to stdout.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(options.LogLevel);

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<GitCommandRunner>();
builder.Services.AddSingleton<GitRepository>();
builder.Services.AddSingleton<VaultLock>();
builder.Services.AddSingleton<CheckpointScheduler>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CheckpointScheduler>());
builder.Services.AddSingleton<VaultSyncService>();
builder.Services.AddSingleton<NotePathResolver>();
builder.Services.AddSingleton<NoteStore>();
builder.Services.AddSingleton<NoteService>();
builder.Services.AddSingleton<ZvecSearchBackend>();
builder.Services.AddSingleton<NoteSearchService>();

var mcp = builder.Services.AddMcpServer()
  .WithStdioServerTransport()
  .WithTools<NotesReadTools>()
  .WithTools<VaultInstructionsReadTools>()
  .WithTools<GitReadTools>();

if (!options.ReadOnly)
{
  mcp.WithTools<NotesWriteTools>()
    .WithTools<VaultInstructionsWriteTools>()
    .WithTools<GitWriteTools>();
}

var host = builder.Build();
var git = host.Services.GetRequiredService<GitRepository>();
try
{
  await git.InitializeAsync();
  if (options.SyncOnStart)
  {
    var vaultLock = host.Services.GetRequiredService<VaultLock>();
    await using (await vaultLock.AcquireAsync())
    {
      await git.SyncAsync();
    }
  }
}
catch (Exception ex)
{
  Console.Error.WriteLine(ex.Message);
  return 1;
}

var zvec = host.Services.GetRequiredService<ZvecSearchBackend>();
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
_ = Task.Run(() => zvec.WarmupAsync(lifetime.ApplicationStopping));

await host.RunAsync();
return 0;
