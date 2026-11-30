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

## The keychain

`secrets` drives the real `LibsecretSecretStore`. It runs only on a private bus, from
`scripts/secrets/check-libsecret.sh`, and refuses anywhere else: the store addresses items with
`service=saffron`, which is what the app's real items carry.
