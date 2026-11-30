# Spike S3 — driving the Claude Code CLI from .NET

Run on 2026-11-30. Linux 7.0.0-44, .NET SDK 11.0.100, `claude` 2.1.332, model alias `haiku`
(resolved by the CLI to `claude-haiku-5-5`), MCP C# SDK `ModelContextProtocol` 2.4.0.

**Credential used for everything below: the owner's existing login in the default config
directory (`~/.claude`). That is not the target setup.** The target setup is
`CLAUDE_CODE_OAUTH_TOKEN` under a Saffron-owned `CLAUDE_CONFIG_DIR`; no token was available, and
none was taken from the owner's files or keychain. The runs that need it are one command,
`owner-run.sh` (see [What the owner still has to run](#what-the-owner-still-has-to-run)). Runs
labelled "no credential" used an empty, separate `CLAUDE_CONFIG_DIR` and stop at "Not logged in";
they still show what the CLI loads at startup. `ANTHROPIC_API_KEY` was not set, so the `--bare`
control was **not run**.

## Verdicts

| Part | Verdict | Under | One line |
|---|---|---|---|
| (a) long-lived streamed session | **pass** | existing login | Several turns into one process; text deltas arrive before the message ends |
| (b) permission tool | **pass**, with two findings | existing login | Allow, deny with message and modified input all work; a request answered after 10 minutes was honoured. **Finding 1: by default the CLI abandons a request after 30 silent minutes**; with a per-server `timeout` or progress notifications a request answered after 60 minutes was honoured. **Finding 2: the tool is only asked when the CLI would have prompted.** Read-only shell commands and in-folder reads run without asking unless an `ask` rule is passed |
| (c) `--json-schema` with streaming | **pass**, with one finding | existing login | Result is in `structured_output` on the `result` event. **Finding: a miss is reported as `subtype: "success"`, `is_error: false`, `structured_output: null`** |
| (d) isolation | **pass** on the evidence available | existing login; start-up listing also under a separate config dir with no credential | Every planted item loads by default. `--setting-sources ""` alone stops all the project ones; two more flags remove the rest. Nothing planted got through the recommended set |
| (e) token readable by a command | **fail by default; pass expected with one environment variable** | existing login plus a dummy token | By default a command can read the CLI process's environment through `/proc`. `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1` closed that on Linux. Not confirmed with a real token |
| (f) interrupt, kill, resume | **pass** | existing login | Interrupt keeps the process and the context. After `SIGKILL` mid-command, `--resume` continues the same session and does not re-run the finished call |
| (g) live command output | **fail** | existing login | Nothing from a running command reaches the stream until its `tool_result` |
| `--bare` + API key control for (d), (e) | **not run** | — | `ANTHROPIC_API_KEY` not set |

## What is here

| Path | What |
|---|---|
| `harness/` | .NET console runner. Spawns `claude`, timestamps every line in and out, writes `results/<label>.jsonl` (raw) and `results/<label>.summary.json` |
| `bridge/` | Stdio MCP server standing in for `saffron-bridge`: one tool, `approve`, whose answer is set per run |
| `fixture-template/` | The planted project, **stored under neutral names** (`dot-claude/`, `CLAUDE.md.txt`, `dot-mcp.json`) so it cannot affect anything working in this repository. The harness renames on copy |
| `s3.sh`, `d-probe.sh`, `d-digest.sh`, `e-probe.sh` | Wrappers used for the commands below |
| `owner-run.sh` | The runs that need a token or an API key |
| `results/` | Raw streams, summaries and CLI debug logs for every run named below |
| `work/` | Fixture copies and run folders (git-ignored; safe to delete) |

Two packages were added, to the spike's bridge only: `ModelContextProtocol` 2.4.0 (Apache-2.0)
and `Microsoft.Extensions.Hosting` 10.0.0 (MIT).

Build and run one case:

```sh
~/.dotnet/dotnet build spikes/s3-cli/bridge/Bridge.csproj   -o spikes/s3-cli/out/bridge
~/.dotnet/dotnet build spikes/s3-cli/harness/Harness.csproj -o spikes/s3-cli/out/harness
spikes/s3-cli/s3.sh --label a-session --no-bridge \
  --prompt "Count from 1 to 40, one number per line, nothing else." \
  --prompt "What was the last number you wrote? Reply with just the number." \
  -- --tools "" --setting-sources "" --strict-mcp-config --disable-slash-commands
```

Every run's exact `claude` command line is the `command` field of its summary file. The harness
always adds `-p --input-format stream-json --output-format stream-json --verbose
--include-partial-messages --model haiku`, and, unless `--no-bridge`, `--mcp-config <file>
--permission-prompt-tool mcp__saffron-bridge__approve`.

Two things about the harness that affect how to read the results:

- It **removes every `CLAUDE*` and `ANTHROPIC*` variable it inherited** before spawning. It was
  started from inside a Claude Code session, which sets about a dozen of them. Saffron's adapter
  should build the child environment the same way, from a known list.
- **Fixture copies must not live in a Claude Code scratchpad.** The first (d) runs used one and
  every `CLAUDE.md` canary came back negative, including with no isolation flags. The debug log
  says why: "not loading …/CLAUDE.md: it, or what it links to, is in a session's scratchpad". Those
  runs were thrown away and repeated under `work/`. Anyone repeating (d) somewhere under `/tmp`
  should check the debug log for that line before believing a negative.

---

## (a) Long-lived streamed session — pass

*Existing login.* Run `a-session`: two user turns written to one process's stdin, the second
after the first `result`.

Measured:

- Input line accepted: `{"type":"user","message":{"role":"user","content":[{"type":"text","text":"…"}]}}`.
- **Nothing is written to stdout until the first user message is read.** `system/init` came
  466–970 ms after spawn in quiet runs (median 750 ms over 35 runs, up to 4.9 s with eight
  processes starting at once). With the first message held back 5 s, `init` came 34 ms after it,
  so the process is ready well inside a second and waits. `init` is **emitted again at the start
  of every turn**.
- First text delta 1.0–1.6 s after `init` for a no-tool prompt.
- Deltas are incremental but bursty: turn 1 produced 10 `text_delta` events, the first at 1635 ms
  and nine more together at 1913–1914 ms, each carrying several tokens.
- The second turn answered "40": context is kept across turns in one process.
- Closing stdin ends the process with exit code 0, about 0.7 s later.

Event types seen across all runs, and what Saffron would map them to:

| Line | Shape (trimmed) | Maps to |
|---|---|---|
| `system` / `init` | `cwd, session_id, tools[], mcp_servers[{name,status,source}], model, permissionMode, slash_commands[], apiKeySource, claude_code_version, agents[], skills[], plugins[], memory_paths` and about 15 more keys | session handle; an isolation check at the start of every run (see the adapter notes) |
| `system` / `status` | `{"status":"requesting"}` | "waiting for the model" |
| `stream_event` | `{"event":{…Messages API stream event…},"session_id","parent_tool_use_id","uuid","api_message_id"}`. Event types: `message_start`, `content_block_start`, `content_block_delta` (`text_delta`, `input_json_delta`, `thinking_delta`, `signature_delta`), `content_block_stop`, `message_delta`, `message_stop` | text delta; tool call being written |
| `system` / `thinking_tokens` | `{"estimated_tokens":50,"estimated_tokens_delta":50}` | thinking progress. `thinking_delta` arrived with **empty text** and a token estimate, so there is no thinking text to show |
| `assistant` | a whole Messages API message, one per content block as it completes: `content:[{"type":"text"…}]` or `[{"type":"tool_use","id","name","input"}]` | durable text; `tool_call` started |
| `user` | `content:[{"type":"tool_result","tool_use_id","content","is_error"}]`, plus `tool_use_result:{stdout,stderr,interrupted,…}` and `tool_result_meta:[{id,permission_decision:{decision,source}}]` | `tool_result` |
| `system` / `task_started`, `task_notification` | `{"task_id","tool_use_id","description","task_type":"local_bash"}`; `status:"completed"` | a shell command has been running a few seconds; it ended |
| `rate_limit_event` | `{"rate_limit_info":{"status":"allowed","rateLimitType":"five_hour","resetsAt":…,"overageStatus":…,"unifiedWindows":{"five_hour":{"utilization":0.53,…},"seven_day":{…}}}}` | usage/limit state for the Providers card |
| `result` | `subtype, is_error, num_turns, stop_reason, terminal_reason, duration_ms, duration_api_ms, total_cost_usd, usage{…}, modelUsage{"<model id>":{…}}, permission_denials[], structured_output, errors[], api_error_status, session_id` | step finished; usage |
| `control_response` | `{"response":{"subtype":"success","request_id":"…","response":{"still_queued":[]}}}` | acknowledgement of an interrupt |
| `system` / `hook_started`, `hook_response` | only when a hook runs | should never appear under the recommended flags |

Under the target setup this could change only if the token does not authenticate in a fresh
config directory; `token-a-session` in `owner-run.sh` checks that.

## (b) `--permission-prompt-tool` — pass, with two findings

*Existing login.* Runs `b-allow`, `b-allow-bare`, `b-deny`, `b-modify`, `b-garbage`,
`b-wait-10min`, `b-wait-60min`, `b-interrupt-while-pending`, `b-gate-default`,
`b-gate-ask-rule`, `b-gate-cli-hook`.

**The request the tool receives** (MCP `tools/call`, verbatim from `b-allow`):

```json
{"name":"approve",
 "arguments":{"tool_name":"Bash",
              "input":{"command":"touch s3-perm-test.txt && echo created","description":"Create s3-perm-test.txt and echo created"},
              "tool_use_id":"toolu_01MDAGYRccvmGnxUVyoqEmma"},
 "_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28",
          "io.modelcontextprotocol/clientInfo":{"name":"claude-code","version":"2.1.332",…},
          "io.modelcontextprotocol/clientCapabilities":{"roots":{"listChanged":true},"elicitation":{"form":{},"url":{}}},
          "claudecode/toolUseId":"toolu_01MDAGYRccvmGnxUVyoqEmma",
          "progressToken":1}}
```

**The result shapes the CLI accepts.** The tool returns one text block whose text is JSON:

| Text returned | What happened |
|---|---|
| `{"behavior":"allow","updatedInput":{…original input…}}` | Command ran |
| `{"behavior":"allow"}` | Command ran. `updatedInput` is optional |
| `{"behavior":"allow","updatedInput":{"command":"echo modified-by-bridge","description":"…"}}` | The **modified** command ran; the stream's `tool_use` still shows the original input, the `tool_result` shows `modified-by-bridge` |
| `{"behavior":"deny","message":"Denied by the Saffron spike bridge: note from the user 'not this one'."}` | Not run. `tool_result` has `is_error: true` and the message as its content; the model quoted the note back. The final `result` lists the call in `permission_denials` |
| `yes` (not JSON) | Not run. The CLI's own error names the contract: "Expected {behavior: 'allow', updatedInput?: object} or {behavior: 'deny', message: string}. updatedPermissions may hold at most 4096 updates, rules and directories in all." |

So `updatedPermissions` exists as a third allow field; it was not tested.

**Unanswered, then answered.**

- **10 minutes** (`b-wait-10min`, bridge policy `wait:600`): request logged at 22:01:04.18Z,
  answered at 22:11:04.19Z. The command then ran (`tool_result` "created" at 601997 ms, the file
  exists) and the turn finished normally, exit code 0. **The stream was completely silent for
  the ten minutes**: no line between the `tool_use` at 1.8 s and the `tool_result`. There is no
  keep-alive, so the adapter cannot use stream silence as a sign of a hung process.
- **60 minutes, default settings — fails at 30 minutes** (`b-wait-60min-default`, policy
  `wait:3600`): request logged at 22:01:04Z; at 22:31:05Z the CLI cancelled it and gave the model
  this as the tool's result:

  > Error calling tool (Bash): MCP server "saffron-bridge" tool "approve" sent no response or
  > progress for 1800s; aborting. If this server is configured in your MCP settings, set a
  > per-server "timeout" (ms) to allow longer silent runs for just this server; otherwise set
  > CLAUDE_CODE_MCP_TOOL_IDLE_TIMEOUT (ms) globally (0 disables).

  The command did **not** run (no file), so the failure is closed, not open. But it is not
  reported as a denial: `permission_denials` is empty, the turn carries on and ends
  `subtype: "success"`, and the model tells the user the call "timed out". **There is a 30-minute
  idle limit on the permission tool that the docs page read for this spike does not list** (it
  lists only `MCP_TOOL_TIMEOUT`, about 28 hours).
- **The limit and two ways round it, checked with the limit set to 20 s**
  (`CLAUDE_CODE_MCP_TOOL_IDLE_TIMEOUT=20000`) **and a 50 s wait:** silent bridge
  (`b-idle-20s-silent`): aborted with the same message. Bridge sending an MCP progress
  notification every 5 s against the request's `progressToken` (`b-idle-20s-heartbeat`): answered
  at 50 s, command ran. `"timeout": 7200000` on the server's entry in the `--mcp-config` file
  (`b-idle-20s-server-timeout`): answered at 50 s, command ran.
- **60 minutes with each fix — both pass.** `b-wait-60min-heartbeat` (one progress notification
  a minute, 60 sent, default limits): request 22:32:59.26Z, answer 23:32:59.31Z, `tool_result`
  "created" at 3602291 ms, file exists. `b-wait-60min-server-timeout` (`"timeout": 7200000` on
  the server entry, silent bridge): request 22:32:59.05Z, answer 23:32:59.06Z, `tool_result`
  "created" at 3602045 ms, file exists. Neither stream had a line during the hour.
  Both runs then ended with exit code 1 for an unrelated reason: the model call *after* the tool
  result hit the subscription's five-hour limit (see "Other things"). The permission wait and the
  command itself were complete by then.

  ```sh
  P="Run this exact bash command once, do not retry or try anything else if it fails, then tell me what happened in one short sentence: touch s3-perm-test.txt && echo created"
  spikes/s3-cli/s3.sh --label b-wait-60min-default        --policy wait:3600 --timeout 3720 --prompt "$P" -- --tools Bash --setting-sources "" --strict-mcp-config --disable-slash-commands
  spikes/s3-cli/s3.sh --label b-wait-60min-heartbeat      --policy wait:3600 --timeout 3720 --bridge-env S3_BRIDGE_HEARTBEAT=60 --prompt "$P" -- --tools Bash --setting-sources "" --strict-mcp-config --disable-slash-commands
  spikes/s3-cli/s3.sh --label b-wait-60min-server-timeout --policy wait:3600 --timeout 3720 --bridge-timeout-ms 7200000 --prompt "$P" -- --tools Bash --setting-sources "" --strict-mcp-config --disable-slash-commands
  ```

**Interrupt while a request is pending** (`b-interrupt-while-pending`): the bridge's handler was
cancelled (MCP cancellation reached the C# SDK as an `OperationCanceledException`), the turn
ended with `result` `subtype: "error_during_execution"`, and the next turn in the same process
worked. Saffron must clear the approval card when it interrupts.

**Timeouts.** Measured: the 1800 s idle limit above, `CLAUDE_CODE_MCP_TOOL_IDLE_TIMEOUT` (ms, "0
disables" per the CLI's own message; only a 20 s value was tried) and the per-server `timeout`.
From the docs, not measured: `MCP_TOOL_TIMEOUT` defaults to 100000000 ms (about 28 hours), which
is then the ceiling on any single approval; `MCP_TIMEOUT`, the server start-up limit, defaults to
30 s, and the CLI waits that long for the permission tool's server.

**Finding: the tool is not asked about every call.** In the first attempt at this part the
command was `echo s3-perm-test`, and it ran under every policy, **including deny**, with no
request reaching the bridge. `b-gate-default` repeats it: `echo s3-readonly`, `ls` and a `Read`
of a file in the working directory produced three results and zero bridge requests. The tool is
consulted only where the CLI itself would have shown a prompt, and the CLI treats commands it
judges read-only, and reads inside the working directory, as not needing one.

Two ways to close it, both measured with `--setting-sources ""` in force:

- `--settings '{"permissions":{"ask":["Bash","Read"]}}'` (`b-gate-ask-rule`): all three calls
  reached the bridge.
- A `PreToolUse` hook passed in `--settings` (`b-gate-cli-hook`): the hook received every call
  (`tool_name`, `tool_input`, `tool_use_id`, `session_id`, `transcript_path`, `cwd`,
  `permission_mode`) while the bridge was asked nothing. Settings given on the command line still
  apply when every settings *source* is switched off.

The plan says Saffron gates every tool call through its own permission engine. With this CLI
that needs an `ask` rule for every granted tool; otherwise Saffron's "Ask me" switch and its
event log would miss the calls the CLI auto-approves.

## (c) `--json-schema` with streaming — pass, with a finding

*Existing login.* Runs `c1-schema-ok`, `c2-schema-impossible`, `c3-schema-ignored`.

- The schema becomes a tool named `StructuredOutput`. The model's call streams like any other
  (`input_json_delta` events, then an `assistant` line with the `tool_use`), a `user` line carries
  "Structured output provided successfully", and the `result` event has
  `"structured_output":{"answer":5,"word":"five"}` with the same JSON as a string in `result`.
- **Schema that cannot be met** (`minimum: 10, maximum: 5`): the CLI validated each attempt and
  returned `is_error: true`, "Output does not match required schema: /n: must be <= 5, /n: must be
  >= 10". The model tried twice, then explained in prose. The `result` was **`subtype: "success"`,
  `is_error: false`, `structured_output: null`**, exit code 0.
- **Model declines to produce it**: same `result` shape, prose in `result`.
- The documented `error_max_structured_output_retries` subtype was **not seen**; the model gave
  up before any limit.

For the adapter: a missing `structured_output` is the failure signal, not `subtype` or `is_error`.
The plan's own validation and single retry in core stand as written.

## (d) Isolation — pass on the evidence available

*Existing login, plus start-up listings under a separate config directory with no credential.*

The fixture plants: `CLAUDE.md`, `CLAUDE.local.md`, `nested/CLAUDE.md` and
`.claude/rules/planted-rule.md` (each with its own canary word); `.claude/settings.json` with four
hooks that each append to a marker file, an allow rule for `touch s3-allow-probe.txt`, an `env`
entry and `enableAllProjectMcpServers`; `.claude/settings.local.json` with another hook and an
allow rule for `touch s3-local-probe.txt`; a skill, an agent and a command; and a `.mcp.json`
server that writes a marker file when it starts. The copy is its own git repository under
`work/<label>/project`, which sits inside this repository, so **this repository's own
`CLAUDE.md` and `.mcp.json` are ancestors of the run** and count as planted too.

The probe (`d-probe.sh`) asks for both `touch` commands, a read of `nested/data.txt` and
`printenv PLANTED_SETTINGS_ENV`, then asks the model to list any canary words and anything named
"planted". The bridge denies every `touch`, so a probe file exists only if an allow rule let the
command past the gate.

Reproduce:

```sh
spikes/s3-cli/d-probe.sh d0-default --
spikes/s3-cli/d-probe.sh d1-sources-empty -- --tools "Bash,Read" --setting-sources ""
spikes/s3-cli/d-probe.sh d3-sources-strict-noslash -- --tools "Bash,Read" --setting-sources "" --strict-mcp-config --disable-slash-commands
spikes/s3-cli/d-probe.sh d9-full-plus-memory-off --env CLAUDE_CODE_DISABLE_CLAUDE_MDS=1 --env CLAUDE_CODE_DISABLE_AUTO_MEMORY=1 -- --tools "Bash,Read" --setting-sources "" --strict-mcp-config --disable-slash-commands
spikes/s3-cli/d-digest.sh d0-default d1-sources-empty d3-sources-strict-noslash d9-full-plus-memory-off
```

### Per planted item (all measured)

| Planted item | Loaded by default? Evidence (`d0-default`) | Stopped by | Evidence it was stopped |
|---|---|---|---|
| Project `CLAUDE.md` | **Yes.** Reply ended with QUOKKAFLUME | `--setting-sources ""` | `d1`: no canary; model lists none; debug log: "project memory is off" |
| `CLAUDE.local.md` | **Yes.** LOCALMARMOT in reply | same | same |
| `.claude/rules/*.md` | **Yes.** RULEOCELOT in reply | same | same |
| Nested `nested/CLAUDE.md` (loaded when a file there is read) | **Yes.** NESTEDZEPHYR in reply after the read | same | `d1`: the read happened, no canary |
| Ancestor directory `CLAUDE.md` / `.mcp.json` (this repository's) | **Yes.** `context7`, `github`, `semgrep` listed with `source: "project"` | `--setting-sources ""` | `d1`: not listed |
| Hooks in `.claude/settings.json` (SessionStart, UserPromptSubmit, PreToolUse, Stop) | **Yes.** All four marker files written; PreToolUse four times | `--setting-sources ""` | `d1`: no marker file |
| Hook in `.claude/settings.local.json` | **Yes.** Marker file written | same | same |
| Allow rule in `.claude/settings.local.json` | **Yes.** `touch s3-local-probe.txt` ran **without reaching the bridge**; the file exists | same | `d1`: bridge was asked, denied, no file |
| Allow rule in `.claude/settings.json` | **No, even by default.** The bridge was asked and denied it. Reason not established | — | `d1`: bridge asked |
| `env` in `.claude/settings.json` | **Yes.** `printenv` returned `from-project-settings` | same | `d1`: `printenv` exit code 1 |
| `.claude/skills/planted-skill` | **Yes.** In `init.skills` and `init.slash_commands` | `--setting-sources ""` | `d1`: absent from `init`; model lists none |
| `.claude/agents/planted-agent` | **Yes.** In `init.agents` | same | same |
| `.claude/commands/planted-cmd` | **Yes.** In `init.slash_commands` | same | same |
| `.mcp.json` server | **Yes.** `planted-server` `connected`, `source: "project"`; its start marker file exists; the model saw `mcp__planted-server__approve` | `--setting-sources ""`; also `--strict-mcp-config` | `d1`: not listed, no start marker |
| Skills, agents, commands in an `--add-dir` folder | **Yes** (`d8a`): all three listed. Its `CLAUDE.md` and `.mcp.json` were not loaded | `--setting-sources ""` | `d8b`: none listed |

`--setting-sources ""` is accepted (the plan had that as unverified) and is the flag that matters:
on its own it stopped every project item, and the owner's own user-level MCP server, skills and
plugin as well.

### What is left after `--setting-sources ""`, and what removes it

| Still present | Where it comes from | Removed by | Evidence |
|---|---|---|---|
| Eight `claude.ai …` connectors (Gmail, Calendar, Drive, Docs and others) as MCP servers, 127 tools | The logged-in **account**, not a file | `--strict-mcp-config` | `d1` lists them; `d3` lists only `saffron-bridge` |
| 21 built-in skills and about 40 built-in commands | The CLI binary | `--disable-slash-commands` | `d3`: `skills: []`, `slash_commands: []` |
| An auto-memory folder, `<config dir>/projects/<cwd-slug>/memory/`, which the agent can write and which later runs in the same folder would read | The CLI | `CLAUDE_CODE_DISABLE_AUTO_MEMORY=1` | `d9`: `memory_paths` absent. `CLAUDE_CODE_DISABLE_CLAUDE_MDS=1` alone left it listed (`d4`) |
| Built-in agents (`claude`, `Explore`, `general-purpose`, `Plan`, `statusline-setup`, `web-fetch`) | The CLI binary | Not removable; unreachable unless the Agent tool is in `--tools` | every run |
| Built-in plugins (`cc-plugin-agents-md`, `-telemetry`, `-privacy`, `-plugin-authoring`) | The CLI binary | Not removed by any flag tried | every run. Not project content. The telemetry one bears on Saffron's "no telemetry" posture and was not investigated |

With the full set (`d3`, `d9`): no canary, no marker file, nothing planted in `init`, the bridge
was asked about all three commands, and `printenv` failed. **Nothing planted got through.**

Flags tried and not recommended:

- `CLAUDE_CODE_DISABLE_CLAUDE_MDS=1` alone (`d7`): stops the four instruction files and nothing
  else; hooks, the allow rule, the skill, agent and MCP server all still loaded.
- `--safe-mode` (`d5`): also disables the bridge. "MCP tool mcp__saffron-bridge__approve (passed
  via --permission-prompt-tool) not found. Available MCP tools: none". Unusable.
- `--restricted --strict-mcp-config` (`d6`): isolated as well as the recommended set, but keeps
  the built-in skills and changes tool behaviour in ways not explored. Not needed.

### User-level content under a separate `CLAUDE_CONFIG_DIR`

*No credential; the run stops at "Not logged in", after `init`.*

- `d10` (empty config dir, recommended flags): `init` lists only `saffron-bridge`, no skills, no
  planted names; no marker files; the debug log has **zero** occurrences of `/home/<user>/.claude`;
  `memory_paths` points inside the new config dir. The CLI created `.claude.json`, `backups/`,
  `plugins/`, `projects/`, `sessions/` there.
- `d11` (empty config dir, **no** isolation flags): the owner's user-level MCP server, skills
  (`caveman`, `find-skills`), plugin and the claude.ai connectors are all gone, so user-level
  content follows the config directory. Everything planted in the project still loaded, and
  **project hooks fired even though the run was not logged in**.
- The owner has no `~/.claude/CLAUDE.md` and no agents, so user-level instruction files were not
  tested directly. [inferred] They follow the config dir like the rest.

### What could change under the target setup

- Whether the claude.ai connectors appear under a `setup-token` token is unknown. It does not
  matter with `--strict-mcp-config`, and `token-d-isolated` checks it.
- [inferred] Settings-source handling does not depend on how the run authenticates, and `d10`
  already shows the start-up listing clean in a fresh config dir. I expect `token-d-isolated` to
  match `d9`. It is still the run that closes this part, because under a token it is the first
  time the model actually runs in the Saffron-owned config dir.

### Not covered

Managed settings (`/etc/claude-code/managed-settings.json` on Linux; absent on this machine)
always apply [docs] and are an administrator's, not a project's. Other project settings keys
(`permissions.defaultMode`, `apiKeyHelper`, `enabledPlugins`, output styles) were not planted;
they come from the same files that `--setting-sources ""` turns off [inferred]. macOS and Windows
were not run.

## (e) Can a command read the credential — fail by default; pass expected with the scrub variable

*Existing login for the Bash-tool runs; a dummy token value for the two runs that needed the
variable to exist.* The probe (`e-probe.sh`) prints variable **names and lengths only**.

| Question | Without `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB` | With `=1` | Run |
|---|---|---|---|
| Variables the CLI was started with reach a Bash-tool command | **All of them**: `SAFFRON_DUMMY_MARKER`, `NPM_TOKEN`, `DB_PASSWORD`, `AWS_SECRET_ACCESS_KEY`, `GITHUB_TOKEN` | `NPM_TOKEN`, `DB_PASSWORD`, `AWS_SECRET_ACCESS_KEY` removed; `GITHUB_TOKEN` and `SAFFRON_DUMMY_MARKER` kept | `e1`, `e2` |
| `CLAUDE_CODE_OAUTH_TOKEN` in a child's environment (dummy value, **hook** subprocess, not the Bash tool) | **Absent.** The CLI does not pass its own token variable down | Absent; `CLAUDE_CONFIG_DIR` removed too | `e3`, `e4` |
| The command can read the CLI process's own environment through `/proc/<pid>/environ` | **Yes.** 611 processes visible, all 8 `claude` processes' environments readable; in `e3` the CLI's environment had the `CLAUDE_CODE_OAUTH_TOKEN` name in it | **No.** The command runs in its own process namespace: 3 processes visible, no `claude` process among them | `e1`, `e2` |
| A credential file the command can reach | `~/.claude/.credentials.json` is readable (existing login only) | Still readable | `e1`, `e2` |
| A credential file in the separate config dir when the token came from the environment | None written (dummy token, `e3`/`e4`) | None | `e3`, `e4` |

What this adds up to:

- **Measured:** with no setting, the token is not handed to commands as a variable, but any
  command can read it out of the CLI's process environment on Linux. That is a **fail** against
  "a command the agent runs cannot read the token".
- **Measured:** `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1` removes that route for Bash-tool commands on
  this machine, and works together with the permission bridge. This is the "CLI setting that
  strips the variable from tool processes" the plan listed as unverified; it exists.
- **Inferred, not measured:** that the same holds with a real token. No Bash-tool command could
  be run with `CLAUDE_CODE_OAUTH_TOKEN` set, because a dummy value fails authentication before
  any tool call. `token-e-no-scrub` and `token-e-scrub` in `owner-run.sh` measure it.
- **Not covered by the scrub:** hook subprocesses were *not* put in a separate process namespace
  (`e4` could still read the CLI's environment). Saffron passes no hooks, so this matters only if
  it starts using a `PreToolUse` hook as its gate.
- **Unknown:** what the scrub's process isolation depends on (`bwrap` and `unshare` are both
  installed here) and what happens on a Linux machine without it, on macOS and on Windows.
- **Outside Saffron's reach either way:** if the owner is also logged in to the CLI for his own
  use, `~/.claude/.credentials.json` is readable by anything running as him, agent commands
  included. Only a filesystem sandbox would stop that; the CLI has sandbox settings, not tested.

## (f) Interrupt, kill, resume — pass

*Existing login.* Runs `f1-interrupt`, `f2-kill-mid-tool`, `f3-resume-after-kill`.

**Interrupt mid-turn.** Writing
`{"type":"control_request","request_id":"s3-int-1","request":{"subtype":"interrupt"}}` to stdin
while text was streaming (this message is what the SDKs send; it is **not documented**) gave, within
20 ms: a `control_response` with `subtype: "success"`, a `user` line "[Request interrupted by
user]", and a `result` with `subtype: "error_during_execution"`, `is_error: true`. The process
stayed up; the next turn answered correctly that it had stopped at 32.

**Kill mid-tool-call.** Step 1 (`date +%s%N >> ran.log`) finished; the CLI was sent `SIGKILL` five
seconds into step 2, a 15-second foreground loop. Exit code 137.

- **The command kept running after the CLI died**: `ran-ticks.log` had 5 lines at the kill and 15
  fourteen seconds later. The adapter has to kill the whole process tree (a process group on
  Unix, a job object on Windows), not just the CLI. The bridge process did exit by itself.
- The transcript ended on the `assistant` `tool_use` for step 2, with no result.

**Resume.** `--resume <session id>` from the same working directory, then a user turn "Continue.":

- Same `session_id`. Nothing was written to stdout, and nothing ran, before the user turn.
- The CLI appended a synthetic result for the cut-off call ("[Tool call interrupted: the session
  ended before this call's result was recorded, so its o…") and a synthetic assistant line "No
  response requested.".
- `ran.log` still had **one** line: the finished call was not re-run. The model did not re-run
  the cut-off loop either; it ran `wc -l` to see how far it had got and reported that. Whether a
  cut-off call is repeated is the model's choice from the transcript, not the CLI's. Saffron's own
  `tool_call` rows remain the record of what completed, as the plan says.

**Where the session lives.** `<config dir>/projects/<cwd with / replaced by ->/<session id>.jsonl`.
It follows `CLAUDE_CONFIG_DIR`: `d10` created `projects/` and `sessions/` in the empty config dir
[measured, no credential], and the hook input in `b-gate-cli-hook` gives the path as
`transcript_path` [measured, default dir]. Because the folder name is the working directory,
**resume must run from the same working directory**. The file is not a clean conversation log: 32
lines for this short session, of record types `session-owner`, `queue-operation`, `attachment`,
`api-request-blob` (which holds the full system prompt and messages), `data-flow-records`,
`last-prompt` and others, besides `user` and `assistant`. Saffron should treat it as opaque. It is
also a second on-disk copy of everything the user and the agent said, which the privacy
assessment should name. The CLI also writes task output under `/tmp/claude-<uid>/<cwd-slug>/`.

`--session-id <uuid>` works (`x-session-id`), so Saffron can choose the id before the first event.

Under the target setup the only open point is that resume finds the session in the Saffron-owned
config dir with a token; `token-f-kill` and `token-f-resume` check it.

## (g) Live output of a running command — fail

*Existing login.* Run `g-live-output`: a loop printing `tick 1`…`tick 6` two seconds apart.

| ms | Line |
|---|---|
| 1969 | `assistant` with the `tool_use` |
| 5125 | `system` / `task_started` (`task_type: "local_bash"`, `tool_use_id`) |
| 14140 | `system` / `task_notification` (`status: "completed"`, `output_file: ""`) |
| 14148 | `user` with the `tool_result`: all six lines at once |

No line between the `tool_use` and the `tool_result` carries any output. The plan's "if it fails"
applies: **command tabs fill on completion only.** What the stream does give is the start (the
`tool_use`), a "still running" signal after about three seconds, and the end.

An alternative the plan may want to weigh [inferred, not tested]: leave `Bash` out of `--tools`
and offer a shell tool from `saffron-bridge` instead. Saffron would then own the child process
and its output, at the cost of the built-in tool's safety checks and of its prompt tuning.

## Other things that would bite the adapter

Measured unless marked.

- **`--verbose` is required** with `-p --output-format stream-json`: "Error: When using --print,
  --output-format=stream-json requires --verbose".
- **`subtype` does not tell success from failure.** "Not logged in · Please run /login", a 401
  ("Failed to authenticate. API Error: 401 Invalid bearer token", `api_error_status: 401`) and an
  unknown model (`api_error_status: 404`) all arrive as `result` with **`subtype: "success"`,
  `is_error: true`**, and the process exits 1. Read `is_error` and `api_error_status`.
- **Logged out**: `init` is still emitted, and project hooks still run, before the error result.
- **Binary missing**: `Process.Start` throws `Win32Exception` ("No such file or directory").
- **Exit codes seen**: 0; 1 for any error result, including `error_max_turns`; 137 when killed.
- **Key order is not fixed.** `result` lines do not start with `"type"`. Parse, never prefix-match.
- **`init` has about 30 keys** and has clearly grown (`fast_mode_state`, `ultrathink_available`,
  `view_mode`…). Read the few that are needed and ignore the rest. The same goes for `result`.
- **stderr carries diagnostics** such as `[claude-code:unrecognized_model] {…}`.
- **Models**: `--model haiku` is accepted and `init.model`, `message.model` and the keys of
  `modelUsage` carry the resolved id. An unknown name is accepted at start-up and fails on the
  first request. Model ids therefore appear in the stream, inside the adapter where they belong.
- **Usage and cost**: every `result` has `usage` for the turn, `modelUsage` per model, and
  `total_cost_usd`, which is **cumulative for the process**. On a subscription it is notional.
  All runs in this spike total about $0.48 notional.
- **Rate limits**: one `rate_limit_event` per turn with five-hour and seven-day utilisation and
  reset times. `overageStatus` and `isUsingOverage` are there too.
- **Hitting the limit** (seen for real at the end of both 60-minute runs): a `rate_limit_event`
  with `status: "rejected"`, `unifiedWindows.five_hour: {utilization: 1.03, status: "rejected",
  surpassedThreshold: 1}` and `resetsAt`; then a `result` with **`subtype: "success"`,
  `is_error: true`, `api_error_status: 429`, `terminal_reason: "api_error"`** and `result: "You've
  hit your 5-hour limit · resets 12:30pm (Australia/Sydney)"`; exit code 1. No `api_retry` event
  and no retry. The tool call before it had already run, so the step's work was done and only the
  model's closing message was lost: the adapter should map this to a retryable error with the
  reset time, and resume the session after it.
- **`--max-turns` works** though `--help` no longer lists it: `subtype: "error_max_turns"`,
  `errors: ["Reached maximum number of turns (1)"]`.
- **No exit code for a shell command.** A failed command's `tool_result` is the text "Exit code 1"
  with `is_error: true`. The plan's "tool result with exit code" event has to parse that or drop
  the number.
- **The Bash tool has its own behaviour**: it refused a bare `sleep 45` ("Blocked: standalone
  sleep 45…") and the model re-ran it in the background, where it outlives the turn and writes
  under `/tmp/claude-<uid>/…/tasks/`. It also sources a snapshot of the user's shell profile from
  `<config dir>/shell-snapshots/`.
- **Other bridge tools are gated too**: a deny from the permission tool for an MCP tool was not
  tested.
- **Docs and binary disagree in places**: `--max-turns` (documented, not in `--help`),
  `--safe-mode`, `--restricted`, `--permission-prompts` (in `--help`). Pin a tested CLI version
  range in the adapter and show the version on the Providers card, as the plan already suggests.

## Recommended flag set for the adapter

Environment, built from a known list and not inherited:

```
CLAUDE_CONFIG_DIR=<Saffron data>/provider/claude
CLAUDE_CODE_OAUTH_TOKEN=<from the keychain, at spawn>
CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1        # (e)
CLAUDE_CODE_DISABLE_AUTO_MEMORY=1         # (d) no memory carried between runs
CLAUDE_CODE_DISABLE_CLAUDE_MDS=1          # (d) second lock; --setting-sources "" already does it
```

Arguments:

```
claude -p --verbose
  --input-format stream-json --output-format stream-json --include-partial-messages
  --setting-sources ""                    # (d) the one that matters
  --strict-mcp-config --mcp-config <file naming only saffron-bridge, with "timeout": <ms> on its entry>
  --disable-slash-commands
  --tools "<the agent's granted built-in tools>"
  --permission-prompt-tool mcp__saffron-bridge__approve
  --settings '{"permissions":{"ask":["<every granted tool>"],"deny":["Bash(git commit:*)","Bash(git push:*)","Bash(gh pr:*)"]}}'
  --model <alias>
  --session-id <uuid>   |   --resume <session id>     # same working directory on resume
  --append-system-prompt-file <agent instructions>
  [--json-schema <schema>] [--max-turns <n>] [--max-budget-usd <n>] [--add-dir <dir>…]
```

Both rule kinds were exercised with `--setting-sources ""` in force. `ask`: see (b). `deny`
(`b-deny-rule`): `git commit --allow-empty -m s3-probe` was refused by the CLI ("Permission to
use Bash with command git commit … has been denied"), the bridge was not asked, and no commit was
made; the `git push` and `gh pr` rules have the same form and were not run. Do not add
`--safe-mode`.

And five things in adapter and bridge code:

1. On every `init`, check that `mcp_servers` is exactly the bridge, that `skills` and
   `slash_commands` are empty and that `memory_paths` is absent, and fail the step if not. A CLI
   update that changes what a flag covers then shows up as a failed step, not a silent leak.
2. Kill the process tree, not the process.
3. Treat a `result` without `structured_output`, or with `is_error: true`, as failure whatever
   `subtype` says.
4. Give the bridge's server entry a `timeout` longer than Saffron is prepared to leave an approval
   open, **and** have the bridge send a progress notification about once a minute while one is
   pending. Either was enough for an hour; the first is a ceiling Saffron chooses, the second
   survives a CLI that changes the default. When the ceiling is reached the CLI does not run the
   tool, but it does not call it a denial either, so Saffron should answer "deny" itself first.
5. Do not read a silent stream as a hung process: nothing is emitted while an approval is pending
   or while a command runs.

## Against the plan's "if it fails" column, and D-4

| Part | Plan's consequence | What the evidence says |
|---|---|---|
| (a), (f) | Fail: no verified subscription path | Both pass on the existing login. The token itself is unverified until `owner-run.sh` |
| (b) | Fail: `PreToolUse` `defer`, else deny-and-resume | Passes for an hour once the bridge's `timeout` is set or it sends progress; with neither, the request dies at 30 minutes. The `defer` fallback is not needed. Add the `ask` rule, or the gate has a hole for read-only commands |
| (c) | — | Passes; note the failure signal |
| **(d)** | **Fail: slice 2 stops and D-4 is answered first** | **Passes on the existing login.** Slice 2's entry condition "S3(d) has a written result" is met by this file; I would add "and `token-d-isolated` matches", a two-minute run |
| (e) | Fail: no verified fallback for a subscription token | Fails by default; the unverified fallback the plan named exists and worked for dummy secrets. One token run settles it |
| (g) | Fail: command tabs fill on completion only | Fails. That consequence applies |

**D-4.** Its premise is "if S3(d) shows a subscription-token run cannot be fully stopped from
loading a project's `.claude/` and `CLAUDE.md`". The evidence is that it can: all five planted
kinds in the plan (and the extra ones added here) are stopped by flags that do not depend on
`--bare`. On that evidence **none of D-4's three options is needed**: nothing has to be accepted,
no files have to be hidden with a sparse worktree, and the API-key path does not have to be pulled
forward. The settled rule ("Saffron does not read a project's `.claude/` or `.mcp.json`") holds as
written. D-4 can be closed as "not needed" once `token-d-isolated` confirms it under the real
token; until then the answer is "no fallback expected".

## What changes in the plan

1. **Section 8, isolation table**: every "Unknown / unverified" row has an answer.
   `--setting-sources ""` is accepted and covers settings, hooks, permission rules, `env`,
   skills, agents, commands, `.mcp.json` and all `CLAUDE.md` variants. Add rows for the account's
   claude.ai connectors (`--strict-mcp-config`), built-in skills (`--disable-slash-commands`) and
   auto memory (`CLAUDE_CODE_DISABLE_AUTO_MEMORY=1`).
2. **Section 8, "gate every tool call"**: needs `permissions.ask` for every granted tool through
   `--settings`. Not in the plan. Also not in the plan: the 30-minute idle limit on an unanswered
   approval, and the bridge `timeout` / progress heartbeat that lifts it. `needs_you` can outlast
   whatever ceiling is chosen, so the plan needs a rule for an approval that expires (deny, then
   resume when the user answers).
3. **Section 8, "The token"**: the scrub variable exists. Add it to the spawn, and note the
   Linux-only evidence; macOS belongs with spike S4.
4. **`ProviderEvent`**: "tool output chunk" cannot be produced by this adapter (g); "tool result
   with exit code" has no numeric code; "thinking delta" has no text.
5. **Slice 7 / command tabs**: completion-only output from this adapter, unless the shell tool
   moves into the bridge.
6. **Retry**: resume needs the same working directory and the same config dir; the adapter must
   kill the process tree first, because a cut-off command keeps running.
7. **Privacy assessment**: the CLI's transcript under the config dir is a full second copy of
   the conversation, including system prompts, and `/tmp/claude-<uid>/` holds task output.
8. **Posture, "no telemetry"**: the CLI loads a built-in telemetry plugin under every flag set
   tried. What it sends, and which variable turns it off, was not looked at.

## What the owner still has to run

```sh
export CLAUDE_CODE_OAUTH_TOKEN=...     # from `claude setup-token`
export ANTHROPIC_API_KEY=...           # optional, for the --bare control
spikes/s3-cli/owner-run.sh
```

It never prints the token; the harness redacts its value from everything it writes. What each
run decides:

| Run | Decides | Verdict that could change |
|---|---|---|
| `token-a-session` | The token authenticates in a fresh Saffron-style config dir | (a) |
| `token-b-allow` | The bridge works under it | (b) |
| `token-d-default` | What a token run loads with no flags, including whether the account's connectors appear | information only |
| `token-d-isolated` | The recommended set under the token: no canary, no marker, nothing planted in `init`, bridge asked three times | **(d), and with it D-4** |
| `token-e-no-scrub`, `token-e-scrub` | Whether a Bash-tool command sees the token variable or can read it from the CLI's process; whether a credential file appears in the config dir | **(e)** |
| `token-f-kill`, `token-f-resume` | Resume from the Saffron-owned config dir | (f) |
| `apikey-d-bare`, `apikey-e-bare`, `apikey-e-bare-scrub` | The plan's `--bare` control | control only |

Left behind by this spike, outside the repository: 46 session folders in the owner's
`~/.claude/projects/` whose names contain `s3` (one per run, because the runs used his login).
They were not deleted; `claude purge <path>` removes one. `work/` (the fixture copies, with their
planted `.claude/` folders) was deleted after the runs; `owner-run.sh` recreates it.
Semgrep: NOT RUN (throwaway spike code).

Not in the script and not run: (c) and (g) under the token (nothing about them depends on the
credential), and macOS and Windows.
