#!/usr/bin/env bash
# The slice 2 manual checks (M-A, M-B, M-C, M-D of features 0002 to 0006) run live: the whole app on the real engine,
# the real Claude Code CLI on model haiku, Saffron's own command sandbox and git, driven over AT-SPI in the isolated
# session run-headless.sh starts (Xvfb, a private bus, no Wayland display). Costs a few cents of Haiku.
#
#   [PHASES="first second third agents workflows"] scripts/fidelity/check-live.sh <empty out-dir>
#   PHASES=feature scripts/fidelity/check-live.sh <empty out-dir>
#   PHASES="many reopen" scripts/fidelity/check-live.sh <empty out-dir>
#   PHASES=connections scripts/fidelity/check-live.sh <empty out-dir>
#   PHASES=answers scripts/fidelity/check-live.sh <empty out-dir>
#   REHEARSE=allow|deny|ask_user|none PHASES=answers scripts/fidelity/check-live.sh <empty out-dir>
#
# The app runs the Debug-only live fixture (src/Saffron.App.Linux/Fidelity/LiveFixture.cs, banner "FIXTURE live: not
# your real data"). The CLI uses its existing login: the folder in SAFFRON_LIVE_CLI (default ~/.claude) is passed to it
# as its config folder. Saffron and this script never read, copy or print anything in it; no token is read from any
# keychain. The CLI itself writes the run's throwaway task text where it keeps history (history.jsonl, todos/ and the
# like); only its projects/ folders for the run are removed. To keep them out of your own login, log in once with
# CLAUDE_CONFIG_DIR=~/.saffron-live-cli claude and run with SAFFRON_LIVE_CLI=~/.saffron-live-cli. The CLI binary is pinned for the run (a link in <root>/bin, first on PATH): the installed one, or with
# SAFFRON_LIVE_VERSION=<v> the installed version <v> beside it. Everything a run makes is under one throwaway root, /var/tmp/saffron-live-<id> (outside every repository:
# the CLI leaves placeholder files where it runs, feature 0004 Z-1; /var/tmp because the sandbox gives commands a /tmp of
# their own): the data folder, a throwaway git repository the project scenarios use, and the folders a scenario writes
# outside the thread's folder. The root, and the session folders the CLI kept for it under <login>/projects/ (matched by
# name, -var-tmp-saffron-live-<id>*, never read), are deleted at the end; KEEP=1 keeps the root.
#
# Five launches by default, and a sixth on request, on the same data folder (drive_live.py says what each phase checks), then checks on the disk. The fourth,
# agents, is slice 3 (features 0007 to 0010): it runs with a HOME of its own (PRIVATE_HOME, so no ~/.saffron of the
# user's is read or written) and picks a second throwaway project, which holds an agent written by hand under .saffron/
# and a copy of this repository's .claude/ (agents, RULES.md, rules/, templates/: read only) to import from. The fifth,
# workflows, is slice 4a (feature 0013): on the same project and with a HOME of its own, a two-agent workflow written by
# hand runs from the agent chip, and its second step is given the first step's returned field with with:; then slice 4b's
# blocks (feature 0016, S4b-1 to S4b-4: a loop, the rounds card, a gate, a run step deciding an if, a report), and the
# chip lists Saffron's own Build with review under the heading Saffron (S4b-0). The sixth, feature, is slice 4's exit
# (feature 0018, AC-10; ADR 0061, point 8): with a HOME of its own, on a third throwaway project that has a check command
# and, in its .saffron, the Feature cycle and its four agents that Saffron shipped until ADR 0071 (copied from the tests'
# fixture, tests/Saffron.Engine.Tests/FeatureCycle), Feature cycle runs from a task to "ready to commit"; Saffron's own
# check before the change fails first (tests.sh needs greet.sh) and the driver answers it Carry on (feature 0023, AC-8,
# AC-9), then approves each workflow gate as a person would and allows the check each time it runs (S4c-1). Its
# developer and reviewer are Saffron's shipped ones, not ones written for the check, so it costs the most of the six
# launches. It runs only when PHASES names it.
# S5d is slice 5d (feature 0037): many, then reopen, one after the other on the same data folder. With two threads working a
# third waits and then starts, Start now begins one over the cap, and one left in Queued at the quit is paused at the
# next launch until Resume is pressed. They too run only when PHASES names them: written 2026-12-22 and not yet run. A notification is not checked, as the
# private bus has no notification server: that is tried on a real desktop.
# S6a is slice 6a (feature 0039): connections, with a HOME of its own whose connections.yml names one local server, a copy
# of our own test server (tests/Saffron.Mcp.Tests/Servers/server.py) under the root. The assistant calls its tool: the card,
# Allow this tool in this thread, the next call without one, taken back, then Deny. It runs only when PHASES names it:
# written 2026-12-23 and not yet run.
# S46 is feature 0046: answers. The permission chip lets the model set for approvals answer; a harmless command is allowed
# with no card, and switched off the next one asks. Each answer is one more call to Claude, to the model
# that passed the approvals test, which the script sets in Settings, not Haiku. It runs only when PHASES names it: written 2026-12-29, rehearsed, and passed live the same day (Claude Code 2.1.355).
# REHEARSE runs that launch with no model, no CLI and no login: scripted turns run the command each task names, and every approval is given the one
# answer (none: the provider can answer no approvals). The window, the engine, the bridge and the sandbox are the real ones, with a HOME of its own.
# It checks this script and the app, and nothing of a model; allow is the one that should pass, the others show what a failure says.
#   logs      no canary (task text, command, Deny note, file names and contents, the project's name), nor the project's
#             path or the worktree's branch, in the app's logs (M-A4, M-B5, M-C6, M-D6)
#   repo      the throwaway repository is as it was apart from the worktree, which went with its thread (M-D3, M-C4)
#   here      nothing was left in this repository (git status is what it was before the run)
# Writes <out-dir>/report.md: each check, pass, fail or skipped, one line of evidence, the screenshots of failures, then
# the estimated cost and the duration. Exits non-zero when a check fails.
# Needs: a Debug build of the Linux head, the claude CLI logged in, kwin_x11, at-spi2-core, python3 with gi (Atspi),
# xwd, ffmpeg, sqlite3 (python), bubblewrap and libseccomp2.
set -u

fail() { echo "check-live: $*" >&2; exit 2; }

[ $# -ge 1 ] || fail "usage: check-live.sh <empty out-dir>"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
REHEARSE="${REHEARSE:-}"
case "$REHEARSE" in
  '') ;;
  allow|deny|ask_user|none) [ "${PHASES:-}" = answers ] || fail "REHEARSE is for PHASES=answers alone" ;;
  *) fail "REHEARSE is allow, deny, ask_user or none" ;;
esac
LOGIN="${SAFFRON_LIVE_CLI:-$HOME/.claude}"
if [ -z "$REHEARSE" ]; then
  [ -d "$LOGIN" ] || fail "no CLI login folder at $LOGIN"
  command -v claude > /dev/null || fail "the claude CLI is not on PATH"
  # The CLI binary is pinned for the whole run: the installed CLI updates itself, and a binary that changes under a pinned
  # runtime is refused (runtime_changed), as it should be. SAFFRON_LIVE_VERSION picks an installed version instead.
  if [ -n "${SAFFRON_LIVE_VERSION:-}" ]; then
    CLI_BINARY="$(dirname "$(readlink -f "$(command -v claude)")")/$SAFFRON_LIVE_VERSION"
  else
    CLI_BINARY="$(readlink -f "$(command -v claude)")"
  fi
  [ -x "$CLI_BINARY" ] || fail "no CLI binary at $CLI_BINARY"
fi
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/Debug/net11.0/Saffron"
[ -x "$SAFFRON_APP" ] || fail "build the Linux head in Debug first"

ID="$(date +%Y%m%d%H%M%S)$(od -An -N3 -tx1 /dev/urandom | tr -d ' \n')"
ROOT="/var/tmp/saffron-live-$ID"
CANARY="zq$(od -An -N4 -tx1 /dev/urandom | tr -d ' \n')"
STATE_DIR="$OUT/state"
STARTED="$(date +%s)"
HERE_STATUS_BEFORE="$(git -C "$REPO" status --porcelain=v1 --untracked-files=all | sort)"

cleanup() {
  if [ "${KEEP:-}" = "1" ]; then
    echo "check-live: KEEP=1, the root is kept: $ROOT"
  else
    rm -rf "$ROOT"
  fi
  # The CLI's session folders for this run's folders, by name only: never read.
  find "$LOGIN/projects" -maxdepth 1 -name "-var-tmp-saffron-live-$ID*" -exec rm -rf {} + 2> /dev/null
  return 0
}
trap cleanup EXIT

mkdir -p "$ROOT/outside" "$ROOT/data" "$ROOT/bin" "$STATE_DIR" || fail "cannot create $ROOT"
SCRIPTED=()
if [ -n "$REHEARSE" ]; then
  # In the CLI's place, under a version the approvals test holds for: a program that only says that it was started, which nothing should do.
  LOGIN="$ROOT/no-login"
  VERSION="$(sed -n 's/.*CheckedRuntimeVersions = \["\([^"]*\)".*/\1/p' "$REPO/src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs")"
  CLI_BINARY="$ROOT/stand-in/${VERSION:?no checked version is listed}"
  mkdir -p "$LOGIN" "$ROOT/turns" "$ROOT/stand-in" || fail "cannot create the stand-in"
  printf '#!/bin/sh\necho started >> "%s"\nexit 1\n' "$ROOT/cli-started" > "$CLI_BINARY" && chmod +x "$CLI_BINARY" || fail "cannot create the stand-in"
  SCRIPTED=("SAFFRON_SCRIPTED_TURNS=$ROOT/turns")
  [ "$REHEARSE" = none ] || SCRIPTED+=("SAFFRON_SCRIPTED_APPROVAL=$REHEARSE")
  echo "check-live: a REHEARSAL: no model is asked and the CLI is not started"
fi
ln -s "$CLI_BINARY" "$ROOT/bin/claude" || fail "cannot pin the CLI"
# The project folder's name carries the canary, so the log search covers it (M-C6).
PROJECT="$ROOT/repo-$CANARY"
mkdir -p "$PROJECT" && git -C "$PROJECT" init -q -b main || fail "git init failed"
printf 'hello\n' > "$PROJECT/README.md"
printf 'line-a\nline-b\nline-c\n' > "$PROJECT/notes.txt"
git -C "$PROJECT" add . && git -C "$PROJECT" -c maintenance.auto=false -c gc.auto=0 -c user.name=live -c user.email=live@invalid commit -qm init || fail "git commit failed"
repo_state() {
  {
    git -C "$PROJECT" for-each-ref --format='%(refname) %(objectname)'
    git -C "$PROJECT" status --porcelain=v1 --untracked-files=all --ignored
    git -C "$PROJECT" worktree list --porcelain | grep -c '^worktree '
    git -C "$PROJECT" stash list
    git -C "$PROJECT" log --all --oneline
    git -C "$PROJECT" count-objects -v
  }
  return 0
}
REPO_BEFORE="$(repo_state)"
# Slice 3's project: one agent written by hand (3a, 3b: its instructions carry the canary, it declares returns:), and the
# Claude-format folder 3c imports from.
AGENTS="$ROOT/agents-$CANARY"
mkdir -p "$AGENTS/.saffron/agents" "$AGENTS/.claude" && git -C "$AGENTS" init -q -b main || fail "git init failed"
printf 'agents\n' > "$AGENTS/README.md"
git -C "$AGENTS" add README.md && git -C "$AGENTS" -c maintenance.auto=false -c gc.auto=0 -c user.name=live -c user.email=live@invalid commit -qm init || fail "git commit failed"
cat > "$AGENTS/.saffron/agents/scribe.md" << SCRIBE
---
name: scribe
description: Writes one file.
model: haiku
tools: [Read, Write]
returns:
  file: { type: text }
  lines: { type: one_of, values: [one, two, many] }
---
You write exactly one file when asked, with the Write tool, in the current folder. Its first line is always: from-instructions-$CANARY
Use only the Write tool, once. Then stop.
SCRIBE
# Slice 4a's workflow: sower returns a word only its own instructions name (it carries the canary, so the log search
# covers it); reaper is given sower.word with with: and returns it, so the word can reach it only through with:.
mkdir -p "$AGENTS/.saffron/workflows" || fail "cannot create the workflows folder"
cat > "$AGENTS/.saffron/agents/sower.md" << SOWER
---
name: sower
description: Returns one word.
model: haiku
returns:
  word: { type: text }
---
You use no tools. Return your declared fields at once: the field word is exactly relay-$CANARY
SOWER
cat > "$AGENTS/.saffron/agents/reaper.md" << 'REAPER'
---
name: reaper
description: Returns the word it was given.
model: haiku
returns:
  echo: { type: text }
---
You use no tools. Under "What you are given" there is a value named seed. Return your declared fields at once: the field
echo is exactly that value, unchanged.
REAPER
cat > "$AGENTS/.saffron/workflows/relay.yml" << 'RELAY'
name: Relay pair
description: sower returns a word; reaper is given it and returns it.
steps:
  - agent: sower
  - agent: reaper
    with:
      seed: sower.word
RELAY
# Slice 4b's blocks (feature 0016, AC-13), all on haiku with as few turns as each check needs:
#   S4b-1  Fix and judge: fixer writes fixed.txt, judge reads it and passes, so the loop ends after round 1; then
#          Never satisfied: stickler always blocks and max_rounds is 1, so the rounds card asks, answered Accept as it is.
#   S4b-2  Note with sign-off: a gate inside a loop; Request changes with a note runs round 2, whose noter is given the
#          note through with:, then Approve ends it.
#   S4b-3  Check decides: the run step runs the project's check command (test -f ready.txt, so it exits 1), and its exit
#          code decides the if, whose agent step is skipped; no model turn.
#   S4b-4  the same thread's report is kept in Saffron's own store, <appData>/reports/<thread>/, and nothing is written
#          into the project's .saffron/reports/ (feature 0020, AC-13; ADR 0063, point 10).
cat > "$AGENTS/.saffron/commands.yml" << 'COMMANDS'
check: test -f ready.txt
COMMANDS
cat > "$AGENTS/.saffron/agents/fixer.md" << FIXER
---
name: fixer
description: Writes fixed.txt.
model: haiku
tools: [Read, Write]
returns:
  summary: { type: text }
---
Use the Write tool once to write the file fixed.txt in the current folder, holding the one line fixed-$CANARY
Then return your declared fields: summary is "wrote fixed.txt".
FIXER
cat > "$AGENTS/.saffron/agents/judge.md" << 'JUDGE'
---
name: judge
description: Passes when fixed.txt is there.
model: haiku
tools: [Read]
returns:
  verdict: { type: one_of, values: [pass, block] }
---
Use the Read tool once on the file fixed.txt in the current folder. If it holds a line that starts with fixed-, the field
verdict is pass; otherwise it is block. Then return your declared fields.
JUDGE
cat > "$AGENTS/.saffron/agents/stickler.md" << 'STICKLER'
---
name: stickler
description: Always blocks.
model: haiku
returns:
  verdict: { type: one_of, values: [pass, block] }
---
You use no tools. Return your declared fields at once: the field verdict is block.
STICKLER
cat > "$AGENTS/.saffron/agents/noter.md" << 'NOTER'
---
name: noter
description: Returns a note.
model: haiku
returns:
  note: { type: text }
---
You use no tools. Under "What you are given" there is a value named feedback. If it is (none) or empty, the field note
is exactly first-draft; otherwise note is exactly that value, unchanged. Return your declared fields at once.
NOTER
cat > "$AGENTS/.saffron/workflows/fix-and-judge.yml" << 'FIXJUDGE'
name: Fix and judge
description: fixer writes a file and judge checks it, until judge passes.
steps:
  - loop:
      until: judge.verdict == "pass"
      max_rounds: 2
      on_exhausted: ask
      steps:
        - id: fixer
          agent: fixer
        - id: judge
          agent: judge
FIXJUDGE
cat > "$AGENTS/.saffron/workflows/never-satisfied.yml" << 'NEVER'
name: Never satisfied
description: stickler always blocks, so the one round runs out and Saffron asks.
steps:
  - loop:
      until: stickler.verdict == "pass"
      max_rounds: 1
      on_exhausted: ask
      steps:
        - id: stickler
          agent: stickler
NEVER
cat > "$AGENTS/.saffron/workflows/sign-off.yml" << 'SIGNOFF'
name: Note with sign-off
description: noter returns a note and you sign it off, until you approve.
steps:
  - loop:
      until: signoff.decision == "accept"
      max_rounds: 3
      on_exhausted: ask
      steps:
        - id: noter
          agent: noter
          with: { feedback: signoff.feedback }
        - id: signoff
          gate:
            show: [noter.note]
SIGNOFF
cat > "$AGENTS/.saffron/workflows/check-decides.yml" << 'CHECK'
name: Check decides
description: the project's check command runs, and its exit code decides whether sower runs; then a report.
steps:
  - id: check
    run: project.commands.check
  - if: check.exit_code == 0
    steps:
      - id: sower
        agent: sower
  - report: { from: all }
CHECK
# Slice 4's exit (S4c-1): a scratch project whose check command is its own tests.sh, which fails until greet.sh exists
# and prints Hello, <name>. Saffron no longer ships Feature cycle (ADR 0071, point 4): the scenario writes the workflow and
# its four agents into the project's .saffron from the tests' fixture; the developer and reviewer come from Saffron's root.
FEATURE="$ROOT/feature-$CANARY"
mkdir -p "$FEATURE/.saffron" && git -C "$FEATURE" init -q -b main || fail "git init failed"
cat > "$FEATURE/README.md" << 'FEATUREREADME'
# Greeter

A tiny POSIX sh project. `sh tests.sh` is its test suite; it must pass before a change is done. Keep feature documents
under docs/features/, proposals under docs/proposals/ and decision records under docs/decisions/.
FEATUREREADME
cat > "$FEATURE/tests.sh" << 'FEATURETESTS'
#!/bin/sh
# The project's tests: greet.sh prints Hello, <first argument>.
[ -f greet.sh ] || { echo "greet.sh is missing"; exit 1; }
[ "$(sh greet.sh World)" = "Hello, World" ] || { echo "sh greet.sh World does not print Hello, World"; exit 1; }
echo "1 test passed"
FEATURETESTS
cat > "$FEATURE/.saffron/commands.yml" << 'FEATURECOMMANDS'
check: sh tests.sh
FEATURECOMMANDS
FEATURE_CYCLE="$REPO/tests/Saffron.Engine.Tests/FeatureCycle"
[ -f "$FEATURE_CYCLE/workflows/feature-cycle.yml" ] || fail "no Feature cycle fixture at $FEATURE_CYCLE"
cp -r "$FEATURE_CYCLE/agents" "$FEATURE_CYCLE/workflows" "$FEATURE/.saffron/" || fail "copying the Feature cycle fixture failed"
git -C "$FEATURE" add . && git -C "$FEATURE" -c maintenance.auto=false -c gc.auto=0 -c user.name=live -c user.email=live@invalid commit -qm init || fail "git commit failed"
# Slice 6a's server: our own test server, which writes each message it is sent to the file seen in its folder. Copied, as a
# script in this repository could be in a project's folder, which Saffron refuses (ADR 0083, amendment 1).
mkdir -p "$ROOT/server/signals" && cp "$REPO/tests/Saffron.Mcp.Tests/Servers/server.py" "$ROOT/server/server.py" || fail "cannot copy the test server"
for part in agents RULES.md rules templates; do
  [ -e "$REPO/.claude/$part" ] && cp -r "$REPO/.claude/$part" "$AGENTS/.claude/"
done

cat > "$STATE_DIR/state.json" << EOF
{"root": "$ROOT", "project": "$PROJECT", "agentsProject": "$AGENTS", "featureProject": "$FEATURE", "relayWord": "relay-$CANARY", "appData": "$ROOT/data/saffron-fixtures/${CHANNEL:-saffron-dev}", "canary": "$CANARY", "rehearse": "$REHEARSE", "cliVersion": "$(basename "$CLI_BINARY")"}
EOF

launch() {
  local phase="$1" pick="${2:-$PROJECT}" private="${3:-}" began status
  began="$(date +%s)"
  # Only a rehearsal has scripted turns: were they left in the caller's environment, a live run would pass with no model.
  env -u SAFFRON_SCRIPTED_TURNS -u SAFFRON_SCRIPTED_APPROVAL ${SCRIPTED[@]+"${SCRIPTED[@]}"} \
    PRIVATE_HOME="$private" PATH="$ROOT/bin:$PATH" SAFFRON_LIVE_CLI="$LOGIN" SAFFRON_LIVE_MODEL=haiku SAFFRON_LIVE_PICK="$pick" SAFFRON_DATA_HOME="$ROOT/data" \
    GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY="python3 '$HERE/drive_live.py' \"\$OUT\" $phase '$STATE_DIR'" \
    "$HERE/run-headless.sh" "$OUT/$phase" --fidelity-fixture live --theme dark > "$OUT/$phase.log" 2>&1
  status=$?
  echo "$phase $(( $(date +%s) - began ))" >> "$STATE_DIR/durations"
  echo "check-live: $phase finished ($status)"
  return 0
}

# PHASES picks launches, for working on one (default the first five; the report says which ran). The agents, workflows
# and feature phases stand alone. feature (S4c-1) stays out of the default because it costs the most to run (a whole
# Feature cycle on a real token): run it with PHASES=feature.
PHASES="${PHASES:-first second third agents workflows}"
for phase in $PHASES; do
  case "$phase" in
    agents|workflows|feature)
      # A HOME of its own unless AGENTS_PRIVATE_HOME=off says otherwise, out loud (infosec 2026-12-07, L-2). Saffron's
      # own root is offered only outside the home folder, so the feature phase needs one to see its developer and reviewer.
      case "${AGENTS_PRIVATE_HOME-1}" in
        1) private=1 ;;
        off) private= ; echo "check-live: the $phase launch uses your real HOME and its ~/.saffron" >&2 ;;
        *) fail "AGENTS_PRIVATE_HOME is 1 or off" ;;
      esac
      pick="$AGENTS"
      [ "$phase" = feature ] && pick="$FEATURE"
      launch "$phase" "$pick" "$private" ;;
    # Always a HOME of its own: the driver writes a connections.yml there, and nothing may touch the user's.
    connections) launch "$phase" "$PROJECT" 1 ;;
    answers) launch "$phase" "$PROJECT" "${REHEARSE:+1}" ;;
    first|second|third|many|reopen) launch "$phase" ;;
    *) fail "unknown phase $phase" ;;
  esac
done
echo "$PHASES" > "$STATE_DIR/phases"

# ---- checks on the disk ---------------------------------------------------------------------------------------------
APPDATA="$ROOT/data/saffron-fixtures/${CHANNEL:-saffron-dev}"
DISK="$STATE_DIR/checks-disk.json"
LEAKS=0
BRANCH="$(python3 -c 'import json, sys; print((json.load(open(sys.argv[1])).get("worktree") or {}).get("branch") or "")' "$STATE_DIR/state.json")"
if [ -d "$APPDATA/logs" ] && [ -n "$(ls -A "$APPDATA/logs")" ]; then
  # The canary is in the tasks, commands, a Deny note, file names and contents, and the project's name; the project's
  # path and the worktree's branch are searched for as well (M-C6).
  LEAKS="$(grep -rlF -e "$CANARY" -e "$PROJECT" ${BRANCH:+-e "$BRANCH"} "$APPDATA/logs" | wc -l)"
  LOGS_STATUS=$([ "$LEAKS" -eq 0 ] && echo pass || echo fail)
  LOGS_EVIDENCE="the canary $CANARY, the project's path${BRANCH:+ and the branch} found in $LEAKS of $(ls "$APPDATA/logs" | wc -l) log file(s)"
else
  LOGS_STATUS=fail
  LOGS_EVIDENCE="no log files were written"
fi
REPO_AFTER="$(repo_state)"
if [ "$REPO_BEFORE" = "$REPO_AFTER" ]; then
  REPO_STATUS=pass
  REPO_EVIDENCE="refs, status (with untracked and ignored files), worktree count and stash are as before the run; no commit by an agent"
else
  REPO_STATUS=fail
  # Counts only: the lines name branches, files and commit subjects, which stay out of the report.
  REPO_DIFF="$(diff <(echo "$REPO_BEFORE") <(echo "$REPO_AFTER") | grep '^[<>]')"
  REPO_EVIDENCE="changed: refs added $(grep -c '^> refs/' <<< "$REPO_DIFF"), refs gone $(grep -c '^< refs/' <<< "$REPO_DIFF"), other lines added $(grep -v '^. refs/' <<< "$REPO_DIFF" | grep -c '^>'), other lines gone $(grep -v '^. refs/' <<< "$REPO_DIFF" | grep -c '^<') (refs, status, worktree count, stash, log, objects)"
fi
HERE_STATUS_AFTER="$(git -C "$REPO" status --porcelain=v1 --untracked-files=all | sort)"
HERE_STATUS=$([ "$HERE_STATUS_BEFORE" = "$HERE_STATUS_AFTER" ] && echo pass || echo fail)
HERE_EVIDENCE="git status is what it was before the run"
if [ "$HERE_STATUS" = fail ]; then
  # By name only: a file someone edited here during the run shows as well, so read the names before blaming the CLI.
  HERE_EVIDENCE="git status changed during the run: $(diff <(echo "$HERE_STATUS_BEFORE") <(echo "$HERE_STATUS_AFTER") | grep '^[<>]' | tr '\n' ';' | cut -c1-300)"
fi
python3 - "$DISK" "$LOGS_STATUS" "$LOGS_EVIDENCE" "$REPO_STATUS" "$REPO_EVIDENCE" "$HERE_STATUS" "$HERE_EVIDENCE" "$REHEARSE" "$ROOT/cli-started" << 'EOF'
import json, os, sys
path, logs, logs_evidence, repo, repo_evidence, here, here_evidence, rehearse, started = sys.argv[1:10]
checks = [
    {"id": "M-B5", "check": "no task text, command, Deny note, file name or contents, project path or name, or branch in the logs (also M-A4, M-C6, M-D6)", "status": logs, "evidence": logs_evidence},
    {"id": "M-D3", "check": "the throwaway repository is unchanged apart from the worktree, which went with its thread (also M-C4)", "status": repo, "evidence": repo_evidence},
    {"id": "HERE", "check": "nothing is left in this repository", "status": here, "evidence": here_evidence},
    {"id": "M-A5", "check": "a tool the CLI adds is refused by the bridge", "status": "skipped", "evidence": "waits for a CLI update that adds a tool (feature 0002, M-A5)"},
]
if rehearse:
    checks.append({"id": "REHEARSAL", "check": "nothing started the CLI", "status": "fail" if os.path.exists(started) else "pass", "evidence": "the program in its place was " + ("" if os.path.exists(started) else "not ") + "started"})
json.dump({"phase": "disk", "checks": checks}, open(path, "w"), indent=1)
EOF

# ---- the report -----------------------------------------------------------------------------------------------------
# Through SQLite's backup, not cp: the app's database is in WAL mode, and the usage rows can still be in its log.
python3 -c 'import sqlite3, sys; s = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True); d = sqlite3.connect(sys.argv[2]); s.backup(d); d.close(); s.close()' \
  "$APPDATA/saffron.db" "$STATE_DIR/saffron.db" 2> /dev/null \
  || echo "check-live: the database could not be copied; the report's cost and event checks will read nothing" >&2
python3 - "$OUT" "$STATE_DIR" "$STARTED" "$ROOT" "$HOME" << 'EOF'
import json, os, sqlite3, sys, time
out, state_dir, started, root, home = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4], sys.argv[5]
checks, announcements = [], []
for phase in ("first", "second", "third", "agents", "workflows", "feature", "many", "reopen", "connections", "answers", "disk"):
    path = os.path.join(state_dir, f"checks-{phase}.json")
    if os.path.exists(path):
        data = json.load(open(path))
        checks += [dict(c, phase=phase) for c in data["checks"]]
        announcements += data.get("announcements", [])
    elif phase != "disk" and phase in open(os.path.join(state_dir, "phases")).read().split():
        checks.append({"id": "DRIVER", "check": f"the {phase} phase ran", "status": "fail", "evidence": f"no results: see {phase}.log", "phase": phase})
# A check left pending in one phase and settled in a later one is reported once, settled.
settled = {(c["id"], c["check"]) for c in checks if c["status"] != "pending"}
checks = [c for c in checks if c["status"] != "pending" or (c["id"], c["check"]) not in settled]
state = json.load(open(os.path.join(state_dir, "state.json")))
totals = {"input": 0, "output": 0, "cache_read": 0, "cache_write": 0, "turns": 0}
db = os.path.join(state_dir, "saffron.db")
if os.path.exists(db):
    with sqlite3.connect(f"file:{db}?mode=ro", uri=True) as connection:
        for (payload,) in connection.execute("select payload_json from event where kind = 'usage'"):
            usage = json.loads(payload)
            totals["input"] += usage.get("input_tokens", 0)
            totals["output"] += usage.get("output_tokens", 0)
            totals["cache_read"] += usage.get("cache_read_tokens", 0)
            totals["cache_write"] += usage.get("cache_write_tokens", 0)
            totals["turns"] += 1
    os.remove(db)
# Claude Haiku 4.5 list prices per million tokens: input 1, 5-minute cache write 1.25, cache read 0.10, output 5.
cost = (totals["input"] * 1.0 + totals["cache_write"] * 1.25 + totals["cache_read"] * 0.10 + totals["output"] * 5.0) / 1e6
durations = dict(line.split() for line in open(os.path.join(state_dir, "durations"))) if os.path.exists(os.path.join(state_dir, "durations")) else {}


def clean(text):
    return str(text).replace(root, "<root>").replace(home, "~").replace("|", "\\|").replace("\n", " ")


failed = [c for c in checks if c["status"] == "fail"]
rehearsal = state.get("rehearse")
heading = "# REHEARSAL, not a live check" if rehearsal else "# Live check report"
ran = (f"No model was asked and no CLI was started: scripted turns, and '{rehearsal}' for every approval" if rehearsal
       else f"Claude Code {state.get('cliVersion', '?')}, model haiku")
lines = [heading, "",
         f"{ran}, {time.strftime('%Y-%m-%d %H:%M')}. "
         f"{len(checks)} checks: {sum(c['status'] == 'pass' for c in checks)} passed, {len(failed)} failed, "
         f"{sum(c['status'] == 'skipped' for c in checks)} skipped.", "",
         "| Check | | Result | Evidence |", "|---|---|---|---|"]
for c in checks:
    lines.append(f"| {c['id']} | {clean(c['check'])} | {c['status']} | {clean(c['evidence'])} |")
if state.get("retries"):
    lines += ["", "Retried once for a model reason: " + "; ".join(clean(r) for r in state["retries"]) + "."]
shots = [c for c in failed if c.get("screenshot")]
if shots:
    lines += ["", "## Failures", ""]
    for c in shots:
        lines.append(f"![{c['id']}]({os.path.relpath(c['screenshot'], out)})")
lines += ["", "## Cost and duration", "",
          f"- Estimated cost: ${cost:.3f} ({totals['turns']} turns; input {totals['input']}, cache write {totals['cache_write']}, "
          f"cache read {totals['cache_read']}, output {totals['output']} tokens at Claude Haiku 4.5 list prices; the database records "
          "tokens, not cost)" + ("; the calls that answer approvals are not in it: the database records none of their tokens" if any(c["phase"] == "answers" for c in checks) else ""),
          f"- Duration: {int(time.time()) - started} s in all; " + ", ".join(f"{k} {v} s" for k, v in durations.items())]
open(os.path.join(out, "report.md"), "w").write("\n".join(lines) + "\n")
print("\n".join(lines))
sys.exit(1 if failed else 0)
EOF
STATUS=$?
echo "check-live: report at $OUT/report.md"
exit "$STATUS"
