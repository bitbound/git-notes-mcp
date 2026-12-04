using System.Diagnostics;
using System.Text;
using Bitbound.GitNotesMcp.Configuration;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Bitbound.GitNotesMcp.Notes;

/// <summary>
/// Runs zvec-grep as a local stdio MCP server. No endpoint or credential is involved.
/// </summary>
public sealed class ZvecSearchBackend(
  NotesOptions options,
  NotePathResolver resolver,
  ILogger<ZvecSearchBackend> logger) : IAsyncDisposable
{
  private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);
  private static readonly TimeSpan IndexTimeout = TimeSpan.FromMinutes(5);

  private readonly SemaphoreSlim _gate = new(1, 1);

  private McpClient? _client;
  private string? _resolvedCommand;
  private volatile string? _unavailableReason;

  public bool IsEnabled => options.ZvecMode != ZvecSearchMode.Disabled && _unavailableReason is null;
  public string? UnavailableReason => _unavailableReason;

  public async ValueTask DisposeAsync()
  {
    await InvalidateAsync();
    _gate.Dispose();
  }

  public async Task<string> SearchAsync(
    string query,
    string? glob,
    int limit,
    CancellationToken cancellationToken)
  {
    var client = await GetClientAsync(cancellationToken);
    var arguments = new Dictionary<string, object?>
    {
      ["root"] = resolver.Root,
      ["query"] = query,
      ["limit"] = Math.Clamp(limit, 1, 50)
    };

    if (!string.IsNullOrEmpty(glob))
    {
      arguments["globs"] = new[] { glob };
    }

    try
    {
      var result = await client.CallToolAsync("zvec_grep_search", arguments, cancellationToken: cancellationToken);
      var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));

      if (result.IsError == true)
      {
        throw new McpException(text.Length > 0 ? text : "zvec-grep returned an error.");
      }

      return text;
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
      throw;
    }
    catch
    {
      await InvalidateAsync();
      throw;
    }
  }

  public async Task WarmupAsync(CancellationToken cancellationToken)
  {
    if (!IsEnabled)
    {
      return;
    }

    try
    {
      await GetClientAsync(cancellationToken);
      logger.LogInformation("zvec-grep natural-language search is ready from {Command}.", _resolvedCommand);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
      throw;
    }
    catch (ZvecUnavailableException ex) when (options.ZvecMode == ZvecSearchMode.Auto)
    {
      _unavailableReason = ex.Message;
      logger.LogWarning("{Reason} Natural-language search uses keyword matching.", ex.Message);
    }
    catch (Exception ex)
    {
      logger.LogWarning(ex, "zvec-grep did not start. Natural-language search will try again on the next request.");
    }
  }

  internal static ProcessStartInfo CreateIndexStartInfo(string target, string root)
  {
    var startInfo = new ProcessStartInfo
    {
      WorkingDirectory = root,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      UseShellExecute = false,
      StandardOutputEncoding = Encoding.UTF8,
      StandardErrorEncoding = Encoding.UTF8
    };

    if (OperatingSystem.IsWindows() && IsShellScript(target))
    {
      startInfo.FileName = "cmd.exe";
      // /s stops cmd from stripping the quotes .NET adds around a path containing spaces.
      startInfo.ArgumentList.Add("/d");
      startInfo.ArgumentList.Add("/s");
      startInfo.ArgumentList.Add("/c");
      startInfo.ArgumentList.Add(target);
    }
    else
    {
      startInfo.FileName = target;
    }

    startInfo.ArgumentList.Add("--index");
    startInfo.ArgumentList.Add("--hidden=true");
    startInfo.ArgumentList.Add(root);
    return startInfo;
  }

  private static bool IsShellScript(string target) =>
    target.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
    || target.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

  private static void TryKill(Process process)
  {
    try
    {
      if (!process.HasExited)
      {
        process.Kill(entireProcessTree: true);
      }
    }
    catch (InvalidOperationException)
    {
    }
  }

  private async Task EnsureIndexedAsync(CancellationToken cancellationToken)
  {
    var target = ResolveCommand();

    using var process = new Process { StartInfo = CreateIndexStartInfo(target, resolver.Root) };
    try
    {
      process.Start();
      // Close stdin so a child can never block reading this server's inherited stdio pipe.
      process.StandardInput.Close();
    }
    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
    {
      throw new ZvecUnavailableException($"'{target}' could not be started. {ex.Message}");
    }

    var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
    var standardError = process.StandardError.ReadToEndAsync(cancellationToken);

    using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeoutSource.CancelAfter(IndexTimeout);

    try
    {
      await process.WaitForExitAsync(timeoutSource.Token);
    }
    catch (OperationCanceledException)
    {
      TryKill(process);
      cancellationToken.ThrowIfCancellationRequested();
      throw new McpException($"'{target} --index' timed out after {IndexTimeout.TotalMinutes:0} minutes.");
    }

    var error = (await standardError).Trim();
    var output = (await standardOutput).Trim();
    var detail = error.Length > 0 ? error : output;

    if (process.ExitCode != 0)
    {
      logger.LogWarning(
        "'{Command} --index' exited with {ExitCode}. {StandardError}",
        target,
        process.ExitCode,
        error);
      throw new McpException(
        $"'{target} --index' failed with exit code {process.ExitCode}. "
        + (detail.Length > 0 ? detail : "The command wrote nothing to stderr or stdout."));
    }

    logger.LogDebug("'{Command} --index' exited with {ExitCode}. {Detail}", target, process.ExitCode, detail);
  }

  private async Task<McpClient> GetClientAsync(CancellationToken cancellationToken)
  {
    if (_client is not null)
    {
      return _client;
    }

    await _gate.WaitAsync(cancellationToken);
    try
    {
      if (_client is not null)
      {
        return _client;
      }

      await EnsureIndexedAsync(cancellationToken);

      var target = ResolveCommand();
      var transport = new StdioClientTransport(new StdioClientTransportOptions
      {
        Name = "zvec-grep",
        Command = target,
        Arguments = ["--server", "--stdio"],
        WorkingDirectory = resolver.Root,
        StandardErrorLines = line => logger.LogDebug("zvec-grep: {Line}", line)
      });

      using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
      connectTimeout.CancelAfter(ConnectTimeout);

      try
      {
        _client = await McpClient.CreateAsync(transport, cancellationToken: connectTimeout.Token);
      }
      catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
      {
        throw new McpException($"Timed out starting '{target} --server --stdio'.");
      }

      logger.LogInformation("Started zvec-grep from {Command}.", target);
      return _client;
    }
    finally
    {
      _gate.Release();
    }
  }

  private async Task InvalidateAsync()
  {
    McpClient? client;
    await _gate.WaitAsync();
    try
    {
      client = _client;
      _client = null;
    }
    finally
    {
      _gate.Release();
    }

    if (client is not null)
    {
      try
      {
        await client.DisposeAsync();
      }
      catch (Exception ex)
      {
        logger.LogDebug(ex, "Disposing the zvec-grep client failed.");
      }
    }
  }

  private string ResolveCommand()
  {
    if (_resolvedCommand is not null)
    {
      return _resolvedCommand;
    }

    var target = ZvecCommandResolver.Resolve(options.ZvecCommand, Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsWindows())
      ?? throw new ZvecUnavailableException($"'{options.ZvecCommand}' was not found on PATH. Install zvec-grep, set GIT_NOTES_ZVEC_COMMAND to its full path, or set GIT_NOTES_ZVEC_ENABLED=false.");

    _resolvedCommand = target;
    return target;
  }
}
