#!/usr/bin/env bash
# Feature 0002 (slice 2a), section 9: the checks that need a credential, under the target setup.
#
#   export CLAUDE_CODE_OAUTH_TOKEN=...   # from `claude setup-token`
#   spikes/s3-cli/owner-run-2a.sh
#
# The developer ran V-3 to V-9, V-11 and V-12 with the CLI's existing login in its default config folder,
# in folders under /tmp. This repeats them with the token in a fresh CLAUDE_CONFIG_DIR per run, in folders
# under spikes/s3-cli/work (git-ignored, under /home), with the spawn contract as built (driver.py: no
# --permission-mode, --permission-prompts none; see the feature's Departures). About eight small haiku
# turns. The token goes to the child's environment only; nothing here prints it.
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
