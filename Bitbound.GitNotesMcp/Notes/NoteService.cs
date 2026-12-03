using Bitbound.GitNotesMcp.Git;
using ModelContextProtocol;

namespace Bitbound.GitNotesMcp.Notes;

public sealed class NoteService(NoteStore store, CheckpointScheduler scheduler, VaultLock vaultLock)
{
  private readonly SemaphoreSlim _mutationLock = new(1, 1);

  public Task<MutationResult<NoteWriteResult>> AppendAsync(
    string path,
    string content,
    CancellationToken cancellationToken) =>
    MutateAsync(() => store.Append(path, content), cancellationToken);

  public Task<MutationResult<NoteWriteResult>> CreateAsync(
    string path,
    string content,
    bool overwrite,
    CancellationToken cancellationToken) =>
    MutateAsync(() => store.Create(path, content, overwrite), cancellationToken);

  public Task<MutationResult<NoteDeleteResult>> DeleteAsync(
    string path,
    CancellationToken cancellationToken) =>
    MutateAsync(() => store.Delete(path), cancellationToken);

  public Task<MutationResult<NoteEditResult>> EditAsync(
    string path,
    string oldText,
    string newText,
    bool replaceAll,
    string? expectedHash,
    CancellationToken cancellationToken) =>
    MutateAsync(() => store.Edit(path, oldText, newText, replaceAll, expectedHash), cancellationToken);

  public Task<MutationResult<NoteMoveResult>> MoveAsync(
    string from,
    string to,
    bool overwrite,
    CancellationToken cancellationToken) =>
    MutateAsync(() => store.Move(from, to, overwrite), cancellationToken);

  public Task<MutationResult<VaultInstructionsContent>> SetInstructionsAsync(
    string content,
    CancellationToken cancellationToken) =>
    MutateAsync(() => store.SetInstructions(content), cancellationToken);

  internal async Task<MutationResult<T>> MutateAsync<T>(Func<T> action, CancellationToken cancellationToken)
  {
    await _mutationLock.WaitAsync(cancellationToken);
    try
    {
      IAsyncDisposable? vaultHandle = null;
      string? lockError = null;
      try
      {
        vaultHandle = await vaultLock.AcquireAsync(cancellationToken);
      }
      catch (Exception ex) when (ex is not OperationCanceledException)
      {
        // File durability outranks git serialization, so a busy or faulty lock still lets the write land.
        lockError = ex.Message;
      }

      try
      {
        var value = action();
        var checkpoint = lockError is not null
          ? new CheckpointResult(true, false, false, null, lockError, null)
          : await scheduler.CheckpointAsync(cancellationToken);
        return new MutationResult<T>(value, checkpoint);
      }
      finally
      {
        if (vaultHandle is not null)
        {
          await vaultHandle.DisposeAsync();
        }
      }
    }
    finally
    {
      _mutationLock.Release();
    }
  }
}
