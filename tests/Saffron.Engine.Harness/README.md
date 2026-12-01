# saffron-harness

A console program for the checks no automated test may make: the real Claude Code CLI on a real token, and
a real Secret Service. It composes the engine as the Linux head does (`SaffronEngine`, the SQLite store, the
CLI adapter, the real log files), with one difference: **the token comes from the environment of the terminal
it is run from, is kept in memory, and is never read from or written to a keychain.** It never prints a token.

```sh
dotnet build tests/Saffron.Engine.Harness/Saffron.Engine.Harness.csproj
H=tests/Saffron.Engine.Harness/bin/Debug/net11.0/saffron-harness
D=$(mktemp -d)              # a data folder for the run; the engine's files go in $D/saffron
```

## The token runs (feature brief 0001, manual checks M1 to M4)

```sh
export CLAUDE_CODE_OAUTH_TOKEN=...          # from `claude setup-token`; do not paste it anywhere else

$H probe --data $D                          # the CLI is found, and its version
$H turn  --data $D --message "Count from 1 to 20, one number per line." --record $D/turn-1.jsonl
$H turn  --data $D --thread <id printed above> --message "What was the last number?"     # resume
$H threads --data $D
$H turn  --data $D --message "Remember the phrase canary-quokka-4417 and say it back."
$H delete --data $D --thread <that id> --canary canary-quokka-4417                       # M4
grep -r -l -F -f <(printf '%s' "$CLAUDE_CODE_OAUTH_TOKEN") $D | wc -l                    # M3: must print 0
```

The M3 line gives `grep` the token as a pattern file on a file descriptor (`printf` is the shell's own, not
a process), so the token is on no command line, where any process of the same user could read it. Never put
it in an argument. The harness itself gives the token to the CLI only in the child's environment.

`turn` prints the reply as it streams, then the thread's final state, the event log rows, and four things a
test cannot know:

- `arguments:` and `environment names:` the CLI was really started with (names only, never a value);
- `init:` what the CLI said it loaded: `tools`, `mcp_servers`, `skills`, `slash_commands`, `plugins`,
  `memory_paths`, `analytics_disabled`;
- `config folder:` the size of the thread's own configuration folder (decision A-2 asks: under about 1 MB);
- `temp folders naming the thread:` what the CLI left under `/tmp/claude-<uid>/`.

`first text after N ms` is the start-up cost of a fresh per-thread configuration folder plus the model's
first token (decision A-2 asks: about 300 ms for the folder; compare a first turn with a resumed one).
Ctrl+C during a turn is Pause.

`--record <file>` keeps every line the CLI wrote. It holds the conversation: delete it when done, and scrub
it (`tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/extract-fixtures.py` shows how) before committing any
part of it as a fixture.

## Without a token

```sh
$H turn --data $D --no-token --message "hello" --record $D/no-token.jsonl
```

The CLI is started under the spawn contract with no token at all. It writes its `init`, then "Not logged in",
and the thread ends Failed with `credential_rejected`. No model call is made. This is enough to check the
environment allow-list, the `init` fields and what the CLI tries to reach before it has a token.

## Slice 2b: the agent asks before a command (feature 0003, section 12.2)

The harness composes the bridge, the hub, the `/proc` inspector and the notifier as the Linux head does; the build puts
`saffron-bridge` beside `saffron-harness`. A turn's approval cards are answered from the command line:

```sh
$H turn --data $D --existing-login --answers allow --message "Run 'date > today.txt' with the Bash tool, once."
$H turn --data $D --existing-login --answers deny --note "not now" --message "Run 'echo hi' with the Bash tool."
$H turn --data $D --existing-login --answers stop8 --message "Run 'ls -la' with the Bash tool."   # Pause after 8 s
$H turn --data $D --existing-login --answers quit5 --message "Run 'ls -la' with the Bash tool."   # quit after 5 s
$H show --data $D --thread <id>             # state, failure and approval cards, event log, as a reopened app
```

`--answers` takes one answer per card, in order: `allow`, `always`, `deny` (with `--note`), `stop[N]` or `quit[N]` (wait
N seconds first, to look at the process tree while the request waits). With none left the harness waits, as a user would.

`--existing-login` signs the CLI in with its own login in `~/.claude`, as the V2a and V2b checks did: for a turn, the
launcher removes the token variable and `CLAUDE_CONFIG_DIR` from the CLI's environment. Nothing is read from or copied out
of the login. The CLI then writes its session under `~/.claude/projects/`; delete those folders afterwards. The preflight
is run as built (no token, a fresh folder).

## Slice 2c: projects and worktrees (feature 0004, section 12.2)

The harness composes Saffron's git, the inotify watch and the isolation canary as the Linux head does.

```sh
$H allow-untested --data $D                 # "Use this version anyway": allows the pinned untested CLI and runs its preflight
$H project-add --data $D --folder <repository>              # Open folder, with the path the picker would hand on
$H projects --data $D                                        # projects, their threads, Missing and Remove from list
$H turn --data $D --existing-login --project <id> --place worktree --base main --message "..."
$H turn --data $D --existing-login --project <id> --place checkout --message "..."
$H delete --data $D --thread <id> [--remove]               # the prompt's facts, then Keep (default) or Remove
$H project-remove --data $D --project <id>
```

Use a throwaway repository: a My checkout thread writes in it. Delete afterwards the worktrees and `saffron/` branches a
Keep left, and the CLI's folders named after the repository and the data folder under `~/.claude/projects/`,
`/tmp/claude-<uid>/` and `~/.cache/claude-cli-nodejs/`.

## Slice 2d: snapshots and the diff (feature 0005, section 14.1)

A project turn now waits for the snapshot of its end before the harness exits, and prints it (`snapshot of the turn's end:`).

```sh
$H changes --data $D --thread <id>                       # both scopes as the Changes panel is told them: files, notes, recording
$H changes --data $D --thread <id> --scope whole --open 1   # and one file's header, lines and timings
```

`--open` prints file content: use a throwaway repository. The thread's store is `$D/saffron/snapshots/<id>/store.git`; any
git reads it (`git --git-dir=... log refs/saffron/threads/<id>/1`). `scripts/fidelity/check-slice2d.sh` with `PARTS=real`
opens the same data folder in the app itself.

## The keychain

`secrets` drives the real `LibsecretSecretStore`. It runs only on a private bus, from
`scripts/secrets/check-libsecret.sh`, and refuses anywhere else: the store addresses items with
`service=saffron`, which is what the app's real items carry.
