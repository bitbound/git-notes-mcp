# Bitbound.GitNotesMcp

An MCP server for creating, reading, editing, searching, and versioning markdown notes in a git repository. Notes stay as plain `.md` files on disk.

## Configuration

The server reads these environment variables at startup.

| Variable | Required | Default | Purpose |
| --- | --- | --- | --- |
| `GIT_NOTES_VAULT_PATH` | yes | | Absolute path to the notes repository. Created when missing. |
| `GIT_NOTES_REMOTE_URL` | yes | | Git remote used for fetch and push. |
| `GIT_NOTES_BRANCH` | no | `main` | Branch to initialize and push. |
| `GIT_NOTES_REMOTE_NAME` | no | `origin` | Remote name. |
| `GIT_NOTES_USER_NAME` | no | global git config | Local `user.name`. |
| `GIT_NOTES_USER_EMAIL` | no | global git config | Local `user.email`. |
| `GIT_NOTES_READ_ONLY` | no | `false` | Register read tools only. |
| `GIT_NOTES_AUTO_COMMIT` | no | `false` | Commit after a mutation once the threshold is reached. |
| `GIT_NOTES_AUTO_COMMIT_MESSAGE` | no | `Automatic checkpoint.` | Message for automatic commits. |
| `GIT_NOTES_AUTO_COMMIT_THRESHOLD` | no | `100` | Changed lines required before an automatic commit. `0` commits after every mutation. |
| `GIT_NOTES_AUTO_PUSH` | no | `false` | Push after automatic commits. Implies auto-commit. |
| `GIT_NOTES_AUTO_FLUSH_SECONDS` | no | `30` | Seconds to coalesce automatic checkpoints into one commit and push. `0` commits after every mutation. |
| `GIT_NOTES_ALLOW_REMOTE_MISMATCH` | no | `false` | Replace an existing remote that points elsewhere. |
| `GIT_NOTES_SYNC_ON_START` | no | `true` | Fast-forward the working copy from the remote at startup. |
| `GIT_NOTES_SYNC_BEFORE_READ` | no | `true` | Fast-forward before `list_notes`, `read_note`, and `search_notes`. |
| `GIT_NOTES_SYNC_MIN_SECONDS` | no | `60` | Minimum seconds between pre-read fetches. `0` fetches before every read. |
| `GIT_NOTES_GIT_TIMEOUT_SECONDS` | no | `60` | Timeout for local git commands. Network commands use twice this value. |
| `GIT_NOTES_MAX_FILE_BYTES` | no | `1048576` | Maximum note size for reads and searches. |
| `GIT_NOTES_ZVEC_ENABLED` | no | `auto` | Natural-language search mode: `auto`, `true`, or `false`. |
| `GIT_NOTES_ZVEC_COMMAND` | no | `zg` | Command or path for the zvec-grep executable. |
| `GIT_NOTES_LOG_LEVEL` | no | `Warning` | Minimum log level. Logs go to stderr. |

Startup creates the directory and repository when needed, writes `.gitignore` and `.gitattributes`, configures the remote, disables commit and tag signing in the vault, and makes an initial commit. It then fast-forwards the working copy from the remote unless `GIT_NOTES_SYNC_ON_START=false`.

Read tools fast-forward the working copy first so a second machine sees notes pushed from elsewhere. The fetch is rate limited to once per `GIT_NOTES_SYNC_MIN_SECONDS`, fast-forward only, and skipped when offline, when local commits have diverged, or in read-only mode. Sync never creates merge commits and never fails a read. A read that could not catch up wraps its payload with a `syncState` and a `warning`, so a stale copy is visible instead of silent.

The vault must be the root of its own repository. A path inside an existing repository is refused instead of touching the parent repository, and the configured branch must already be checked out.

Push commits pending changes, merges the remote branch when behind, then pushes. A merge that conflicts is aborted and the error names the conflicting paths, and the commits stay local until `git merge` is run in the vault. Tag creation commits pending changes before tagging.

Automatic checkpoints are coalesced behind `GIT_NOTES_AUTO_FLUSH_SECONDS`. The first mutation after the window commits inline, and further mutations inside the window are deferred and marked `deferred` in their result. A background timer flushes the trailing writes once the window passes, and graceful shutdown makes one bounded best-effort flush. Set `0` to commit after every mutation. `flush_notes` commits and pushes deferred changes on demand, and `git_status` reports the last checkpoint error so a failed push stays visible. Server processes sharing one checkout serialize writes and git operations through a lock file under the git directory, so concurrent app sessions cannot interleave appends or race a startup merge. A write whose lock wait times out still lands on disk and its checkpoint reports the lock error.

## Tools

| Tool | Access | Purpose |
| --- | --- | --- |
| `search_notes` | read | Text or regex search with line numbers, numbered context lines, and a hash for `edit_note`. Uses zvec-grep when configured. |
| `read_note` | read | Read a note, a heading section, or a line range. |
| `list_notes` | read | List notes with sizes and modified times. |
| `create_note` | write | Create a note, optionally replacing an existing one. |
| `edit_note` | write | Replace an exact string, with a stale-write hash check. |
| `append_note` | write | Append text and create the note if needed. |
| `move_note` | write | Move or rename a note. |
| `delete_note` | destructive | Delete a note. |
| `get_vault_instructions` | read | Read the vault's instructions file, `INSTRUCTIONS.md` at the vault root. |
| `set_vault_instructions` | write | Create or replace the instructions file, or clear it with empty content. |
| `git_status` | read | Branch, last commit, dirty files, ahead and behind counts, changed lines, and the sync state after fetching. `Diverged` means local commits are stuck until `git merge` is run in the vault. |
| `commit_notes` | write | Commit all changes with a message. |
| `push_notes` | write | Commit pending changes, fetch, merge when behind, then push. |
| `create_tag` | write | Commit pending changes, then create an annotated tag. |
| `flush_notes` | write | Commit and push deferred changes now instead of waiting for the flush window. |

`INSTRUCTIONS.md` is excluded from `list_notes` and `search_notes` results, and reads through `read_note`.

Write tools are not registered when `GIT_NOTES_READ_ONLY=true`.

## Semantic search

Natural-language search uses [zvec-grep](https://github.com/zvec-ai/zvec-grep) whenever it can. At startup the server resolves `GIT_NOTES_ZVEC_COMMAND` on PATH, builds the index itself with `zg --index --hidden=true <vault>`, and starts `zg --server --stdio` as a child that lives until the server exits, so a fresh vault needs no setup. The `--hidden` flag includes dotfolders such as `.user` in the index, while zvec-grep still excludes `.git` and `.zvec-grep` itself. Indexing uses the default local embedding model, which zvec-grep downloads to `~/.zvec-grep/models` on first use, and zvec-grep refreshes an existing index in the background as you search. Nothing leaves the machine, and no endpoint or token is involved.

Warm-up runs in the background, so it never delays the first tool call. When the command does not resolve, `auto` records the reason and every later search uses the built-in keyword search and reports it in `fallbackReason`. A failed index attempt is retried on the next search. Set `GIT_NOTES_ZVEC_ENABLED=false` to skip the child process, the index, and the model download entirely, or `true` to retry zvec-grep on every search instead of settling for keyword matching. Regex and case-sensitive searches always use keyword search.

## Build and test

```dotnetcli
dotnet build Bitbound.GitNotesMcp.slnx
dotnet run --project Tests/Bitbound.GitNotesMcp.Tests/Bitbound.GitNotesMcp.Tests.csproj
```

## Run

```dotnetcli
dnx Bitbound.GitNotesMcp
```

MCP client entry:

```json
{
  "mcpServers": {
    "git-notes": {
      "command": "dnx",
      "args": ["Bitbound.GitNotesMcp"],
      "env": {
        "GIT_NOTES_VAULT_PATH": "/absolute/path/to/notes",
        "GIT_NOTES_REMOTE_URL": "git@github.com:you/notes.git"
      }
    }
  }
}
```

## Local publish

Both scripts pack into `NUGET_LOCAL_SOURCE` when set, otherwise `~/.nuget/local-packages`, and bump the patch version from the highest package already there. Each pack produces a pointer package plus self-contained per-RID packages (`win-x64`, `linux-x64`, `osx-arm64`), so no .NET runtime needs to be installed on the target machine. `dotnet tool install` and `dnx` pick the matching RID automatically.

```powershell
./publish-local.ps1
```

```bash
./publish-local.sh
```

The local folder is registered as the `bitbound-local` NuGet source.
