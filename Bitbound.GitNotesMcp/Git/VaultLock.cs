using System.Text;
using Bitbound.GitNotesMcp.Configuration;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace Bitbound.GitNotesMcp.Git;

/// <summary>
/// Serializes vault writes and git operations across server processes sharing one checkout.
/// The lock is a file under the git dir held open with FileShare.None, so a crashed holder frees it automatically.
/// </summary>
public sealed class VaultLock(NotesOptions options, GitCommandRunner git, ILogger<VaultLock> logger)
{
  private readonly SemaphoreSlim _gate = new(1, 1);

  private FileStream? _handle;
  private int _holdCount;
  private string? _lockPath;

  public async Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken = default)
  {
    await _gate.WaitAsync(cancellationToken);
    try
    {
      if (_holdCount > 0)
      {
        _holdCount++;
        return new Releaser(this);
      }

      var path = await ResolveLockPathAsync(cancellationToken);
      _handle = await OpenWithRetryAsync(path, cancellationToken);
      _holdCount = 1;
      return new Releaser(this);
    }
    finally
    {
      _gate.Release();
    }
  }

  public async ValueTask<bool> TryAcquireAsync(CancellationToken cancellationToken = default)
  {
    await _gate.WaitAsync(cancellationToken);
    try
    {
      if (_holdCount > 0)
      {
        return false;
      }

      var path = await ResolveLockPathAsync(cancellationToken);
      try
      {
        _handle = Open(path);
        _holdCount = 1;
        return true;
      }
      catch (IOException)
      {
        return false;
      }
    }
    finally
    {
      _gate.Release();
    }
  }

  internal async Task ReleaseAsync()
  {
    await _gate.WaitAsync();
    try
    {
      if (_holdCount == 0)
      {
        return;
      }

      _holdCount--;
      if (_holdCount == 0)
      {
        _handle?.Dispose();
        _handle = null;
      }
    }
    finally
    {
      _gate.Release();
    }
  }

  private static FileStream Open(string path)
  {
    var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    try
    {
      stream.SetLength(0);
      var payload = Encoding.UTF8.GetBytes($"{Environment.ProcessId} {DateTimeOffset.UtcNow:O}\n");
      stream.Write(payload);
      stream.Flush(flushToDisk: true);
      return stream;
    }
    catch
    {
      stream.Dispose();
      throw;
    }
  }

  private async Task<FileStream> OpenWithRetryAsync(string path, CancellationToken cancellationToken)
  {
    var budget = TimeSpan.FromSeconds(options.GitTimeoutSeconds);
    var started = DateTimeOffset.UtcNow;
    while (true)
    {
      try
      {
        return Open(path);
      }
      catch (IOException)
      {
        if (DateTimeOffset.UtcNow - started >= budget)
        {
          logger.LogWarning("The vault lock at {Path} is held by another process after {Seconds}s.", path, budget.TotalSeconds);
          throw new McpException($"The vault lock is held by another process. Waited {budget.TotalSeconds:0}s for {path}.");
        }

        await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
      }
    }
  }

  private async Task<string> ResolveLockPathAsync(CancellationToken cancellationToken)
  {
    if (_lockPath is not null)
    {
      return _lockPath;
    }

    // A linked worktree keeps its real git dir elsewhere, so ask git rather than assuming <vault>/.git.
    var result = await git.RunAsync(["rev-parse", "--absolute-git-dir"], throwOnFailure: false, cancellationToken: cancellationToken);
    if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
    {
      throw new McpException("Could not locate the vault git directory for the lock file.");
    }

    _lockPath = Path.Combine(result.StandardOutput.Trim(), "git-notes.lock");
    return _lockPath;
  }

  private sealed class Releaser(VaultLock owner) : IAsyncDisposable
  {
    public async ValueTask DisposeAsync() => await owner.ReleaseAsync();
  }
}