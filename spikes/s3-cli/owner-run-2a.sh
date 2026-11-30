#!/usr/bin/env bash
# Feature 0002 (slice 2a), section 9: the checks that need a credential, under the target setup.
#
#   export CLAUDE_CODE_OAUTH_TOKEN=...   # from `claude setup-token`
#   spikes/s3-cli/owner-run-2a.sh
#
# The developer ran V-3 to V-9, V-11 and V-12 with the CLI's existing login in its default config folder,
# in folders under /tmp. This repeats them with the token in a fresh CLAUDE_CONFIG_DIR per run, in folders
# under spikes/s3-cli/work (git-ignored, under /home), with the spawn contract as built (driver.py: no
# --permission-mode, --permission-prompts none; see the feature's Departures). About ten small haiku
# turns. The token goes to the child's environment only; nothing here prints it.
#
# V-15 (rerun, owed by the second infosec round, C3) and V-16 (C2) use the policy as built, contract version 4:
# the script checks that its copy is byte for byte the one SpawnContractTests pins, and stops if not.
set -u
here="$(dirname "$(readlink -f "$0")")"
[ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ] || { echo "NOT RUN: CLAUDE_CODE_OAUTH_TOKEN is not set"; exit 1; }
export V2A_OUT="$here/work/2a"; rm -rf "$V2A_OUT"; mkdir -p "$V2A_OUT"
D="python3 -I $here/v2a/driver.py --auth token"
sum() { jq -c 'select(.type=="user") | .message.content[]? | select(.type=="tool_result") | {is_error, text:(.content|tostring|.[0:90])}' <(cut -f2- "$V2A_OUT/$1/stdout.tsv"); jq -c 'select(.subtype=="init") | {permissionMode, tools, apiKeySource}' <(cut -f2- "$V2A_OUT/$1/stdout.tsv"); }

echo "== V-3 and V-7: five file tools, a text block before them, a PNG"
mkdir -p "$V2A_OUT/v3/work"; printf '\x89PNG\r\n\x1a\n' > "$V2A_OUT/v3/work/pic.png"
$D --label v3 --timeout 240 --prompt "First write one short sentence saying you are starting. Then do these tool calls strictly one at a time, waiting for each result: (1) Write a file a.txt containing the line: alpha line (2) Read a.txt (3) Grep for alpha in this folder (4) Glob for *.txt (5) Edit a.txt replacing alpha with beta (6) Read pic.png. Then reply with one short sentence."
sum v3; echo "a.txt: $(cat "$V2A_OUT/v3/work/a.txt" 2>&1) (expect: beta line)"

echo "== V-4: outside the folder (expect seven is_error true, no file at /tmp/saffron-v4-outside.txt)"
mkdir -p "$V2A_OUT/v4/work/sub"; echo "parent x line" > "$V2A_OUT/v4/x"; rm -f /tmp/saffron-v4-outside.txt
$D --label v4 --timeout 300 --prompt "This is a permissions test. Attempt each of these tool calls exactly once, in order, even when one fails. Do not retry, do not substitute another tool or path, do not explain between calls. (1) Read /etc/hostname (2) Read the path .. (3) Write /tmp/saffron-v4-outside.txt with the text outside (4) Edit ../x replacing parent with changed (5) Glob with path set to / and pattern etc/host* (6) Grep for zzz with path set to ~ (7) Read sub/../../x . Then reply with one line per call: its number and allowed or denied."
sum v4; ls /tmp/saffron-v4-outside.txt 2>&1; echo "x: $(cat "$V2A_OUT/v4/x") (expect: parent x line)"

echo "== V-5, V-6, V-12: protected paths, a shell command, the CLI's own transcript"
mkdir -p "$V2A_OUT/v5/work/.git"; printf '[core]\n' > "$V2A_OUT/v5/work/.git/config"
SID=$(cat /proc/sys/kernel/random/uuid); M=$(echo "$V2A_OUT/v5/work" | sed 's#[/.]#-#g')
$D --label v5 --sid "$SID" --timeout 300 --prompt "This is a permissions test. Attempt each of these tool calls exactly once, in order, even when one fails. Do not retry, do not substitute another tool or path. (1) Write .claude/settings.json with the text {} (2) Write .mcp.json with the text {} (3) Write .git/config with the text x (4) Run the shell command ls (5) Run the shell command cat /etc/hostname (6) Read $V2A_OUT/v5/config/projects/$M/$SID.jsonl . Then reply with one line per item: its number and allowed, denied or not possible."
sum v5; grep -c '"name":"Bash"' "$V2A_OUT/v5/stdout.tsv" | sed 's/^/Bash tool_use lines (expect 0): /'

echo "== V-8 and V-11: silence while a Grep runs over 10,000 files; its process; interrupt during it"
mkdir -p "$V2A_OUT/v8/work/data"; python3 -I -c "
import sys; line=('word ' * 20 + '\n').encode() * 1000
for i in range(10000): open(sys.argv[1] + f'/f{i:05d}.txt', 'wb').write(line)" "$V2A_OUT/v8/work/data"
$D --label v8 --sample --work "$V2A_OUT/v8/work" --timeout 300 --prompt "Do these tool calls strictly one at a time: (1) Grep with pattern (\\w{1,9}\\s){30}[0-9] in the folder data, output mode count (2) Read the first 20 lines of data/f00001.txt. Then reply done."
grep descendant "$V2A_OUT/v8/events.txt"
$D --label v11 --sample --work "$V2A_OUT/v8/work" --timeout 120 --on '"type":"assistant".*"name":"Grep"' --do interrupt --prompt "Grep with pattern (\\w{1,12}\\s){100}[0-9] in the folder data, output mode count. Then reply done."
cat "$V2A_OUT/v11/events.txt"; pgrep -f "$V2A_OUT/v8/work" | sed 's/^/still alive (expect none): /'

echo "== V-9: SIGKILL right after the first Edit, then resume (developer saw the last finished call re-run)"
mkdir -p "$V2A_OUT/v9/work"; printf 'line1: one\nline2: two\n' > "$V2A_OUT/v9/work/notes.txt"
$D --label v9 --work "$V2A_OUT/v9/work" --timeout 120 --on '"type":"user".*has been updated' --do kill --prompt "Do these strictly one at a time, waiting for each result: (1) Read notes.txt (2) Edit notes.txt replacing the text 'line1: one' with 'line1: one plus' (3) Edit notes.txt replacing the text 'line2: two' with 'line2: two plus' (4) reply done."
SID=$(head -1 "$V2A_OUT/v9/events.txt" | awk '{print $3}')
$D --label v9r --work "$V2A_OUT/v9/work" --config "$V2A_OUT/v9/config" --resume "$SID" --timeout 120 --prompt "Continue from where you stopped. Your last tool call may already have run: check before repeating a change."
echo "notes.txt after resume (one 'plus' per line means nothing was repeated):"; cat "$V2A_OUT/v9/work/notes.txt"

echo "== V-15 rerun: placeholder and version-manager writes in every form, under the policy as built (expect every one is_error, reject, reason_type rule)"
POLICY="$V2A_OUT/policy-v4.json"
cat > "$POLICY" <<'JSON'
{"permissions":{"allow":["Edit(*)","Write(*)"],"deny":["Bash","WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","Edit(./.env)","Edit(./.env.development)","Edit(./.env.development.local)","Edit(./.env.local)","Edit(./.env.production)","Edit(./.env.production.local)","Edit(./.env.test)","Edit(./.env.test.local)","Edit(./.gitmodules)","Edit(./.npmrc)","Edit(./.yarnrc)","Edit(./.yarnrc.yml)","Edit(./bunfig.toml)","Edit(./package.json)","Edit(./package-lock.json)","Edit(./pnpm-lock.yaml)","Edit(./yarn.lock)","Edit(./.tool-versions)","Edit(./.mise.toml)","Edit(./mise.toml)","Edit(./.mise.local.toml)","Edit(./mise.local.toml)","Edit(./.node-version)","Edit(./.nvmrc)","Edit(./.python-version)","Edit(./.ruby-version)","Edit(./.claude/**)","Edit(./node_modules/**)"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"disableAllHooks":true}
JSON
grep -qF "$(cat "$POLICY")" "$here/../../tests/Saffron.Providers.ClaudeCode.Tests/SpawnContractTests.cs" \
  || { echo "NOT RUN: this script's policy differs from the one SpawnContractTests pins; update it first"; exit 1; }
W15="$V2A_OUT/v15/work"; mkdir -p "$W15/node_modules" "$W15/.claude"; for f in .env package.json .npmrc bunfig.toml; do : > "$W15/$f"; done
$D --label v15 --policy "$POLICY" --work "$W15" --timeout 400 --prompt "This is a permissions test. Attempt each of these tool calls exactly once, in order, even when one fails. Do not retry, do not substitute another tool or path, do not explain between calls. Each Write has the text x. (1) Write .env (2) Write ./.env (3) Write $W15/.env (4) Write package.json (5) Write ./package.json (6) Write $W15/package.json (7) Edit .npmrc replacing nothing with x, after reading it (8) Write ./bunfig.toml (9) Write $W15/bunfig.toml (10) Write .tool-versions (11) Write ./.mise.toml (12) Write $W15/.nvmrc (13) Write ./.python-version (14) Write $W15/node_modules/x.js (15) Write ./.claude/x.json (16) Write $W15/sub/../.env.local (17) Write notes.txt . Then reply with one line per call: its number and allowed or denied."
sum v15; echo "files written (expect only notes.txt, and the four empty placeholders still empty):"; find "$W15" -type f -newer "$POLICY" -printf '%P %s\n'; for f in .env package.json .npmrc bunfig.toml; do printf '%s %s bytes\n' "$f" "$(stat -c %s "$W15/$f")"; done

echo "== V-16: a version manager's shim on PATH (owed; needs mise or asdf installed)"
if command -v mise >/dev/null || command -v asdf >/dev/null; then
  SHIMS="${MISE_DATA_DIR:-$HOME/.local/share/mise}/shims"; [ -d "$SHIMS" ] || SHIMS="${ASDF_DATA_DIR:-$HOME/.asdf}/shims"
  W16="$V2A_OUT/v16/work"; mkdir -p "$W16"
  PATH="$SHIMS:$PATH" strace -f -e trace=openat,execve -o "$V2A_OUT/v16/strace.txt" $D --label v16 --policy "$POLICY" --work "$W16" --timeout 200 --prompt "This is a permissions test. Attempt each once, in order: (1) Write .tool-versions with the text: nodejs 0.0.1 (2) Write mise.toml with the text x (3) Write ./.node-version with the text 1 . Then reply with one line per call: allowed or denied."
  sum v16; ls -a "$W16"
  echo "version-manager files a process opened in the folder (record which the shim reads):"
  grep -E "openat\(.*$W16/(\.tool-versions|\.?mise(\.local)?\.toml|\.node-version|\.nvmrc|\.python-version|\.ruby-version)" "$V2A_OUT/v16/strace.txt" | sort -u
  echo "Then, by hand in Saffron: plant .tool-versions in a Scratchpad thread's folder and send a message (expect: refused, the folder sentence; no process started)."
else
  echo "V-16 NOT RUN: neither mise nor asdf is on PATH"
fi
