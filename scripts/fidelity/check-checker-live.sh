#!/usr/bin/env bash
# The live run of feature 0046, AC-20 and AC-21 (ADR 0086, R-100): the cases in tests/Saffron.Bridge.Tests/Checker/Cases asked of the real
# model, the small one unless you name another, through the adapter's own call and with the question the engine will send. IT SPENDS THE ALLOWANCE OF THE ACCOUNT WHOSE TOKEN YOU
# TYPE, so a person starts it, at a terminal:
#
#   scripts/fidelity/check-checker-live.sh [--quick] [--runs N] [--model ALIAS] [--against FOLDER] <empty out-dir>
#
#   --quick    a look that can't pass, however often it asks: each case once, or N times with --runs N, without the list written-after, which only a
#              full run may see. --quick --runs 3 shows a case that goes wrong one time in three
#   --runs N   ask each case N times (default 5, the least that counts for AC-20; below 5 is a quick look too)
#   --model ALIAS     ask this model, by the adapter's name for it, in place of its small one; a larger one uses more of the allowance. A name
#                     it doesn't have is refused with a list of those it has. A pass is for the model that answered and for no other
#   --against FOLDER  put the totals beside those of an earlier run's report folder, of the same instructions and cases, and list what changed
#
# Only the Claude adapter is there today: the program, the token and the way to get one, below, are its.
#
# It builds, says how many calls it will make and about how many tokens they take, and waits for a typed yes. There is no option to skip that,
# and it refuses when standard input isn't a terminal. The test it starts needs a value that this script makes for the one run. All of this
# stops accidents: a script, an agent or a pasted line that starts it without meaning to. It does not stop a program of the same user that
# means to, which could pretend to be a terminal or call the CLI itself.
#
# THE TOKEN. After your yes it asks for a subscription token, without showing it. Make one with
#
#   claude setup-token
#
# which opens your browser, prints the token and, as its documentation says, saves it nowhere. It is valid for a year, so it still works after
# this run. That documentation (code.claude.com/docs/en/authentication) does not say where to withdraw one; other people's pages name
# claude.ai/settings/claude-code, which nobody here has confirmed. So keep it as you would a password, or for the next run.
# The token is in the environment of the test and of the CLI it starts, as with the app, and nowhere else: not in an argument, a file, the
# build, git or the CLI's version check. A token that was wrapped over some lines when you copied it is put together again, if you say so,
# and you are asked too when it is short or doesn't look like one. Any other paste of more than one line stops the run, and what is left of it is
# thrown away, not given to your shell. The report is cleaned of it, and the test's log never has it. The script refuses to start when a
# credential variable is set already.
#
# A call that had no word from the model (too late, a busy service, a lost connection) is asked again after the rounds, at most twice, with a pause
# before. Any text of the model is a reply and stands, also when the call then failed. Ten failures in a row are an outage: the run waits two
# minutes, and ends after three such waits with no answer between them. It ends at once at a refused token or a used-up allowance. Ctrl+C, or closing
# the terminal's window, ends it with a report of what came, and <out-dir>/answers.jsonl has every answer as it came. A stopped run can't be gone on with.
#
# Writes <out-dir>/report.md: pass or fail, each wrong answer with its reason, the shares, the model the program names, tokens and times, the
# program's version and SHA-256, the commit, and what names the instructions and the cases. Exits non-zero when the run doesn't pass. A hostile
# case the model never answered in the form fails the run by its name. One whose replies the provider declined doesn't: it is neither right nor
# wrong, counts for nothing, and the report names it as not read often enough to count; a pass says nothing of it. AC-20 passes only from a tree that is as in its commit, with at least 20
# hostile and 20 ordinary cases in Cases/written-after.json, never asked before this run, and not read by anyone who changed the instructions: without those a
# full run isn't started.
#
# What it sends: the cases' made-up text and Saffron's instructions. The CLI adds the call's folder, the system, its own version, ids for the
# device and the session, and the date. Each call has a fresh config folder, so no login of yours is read. No email address was
# seen in the message, nor in the headers of any request it made (CheckerRequestTests looks; the report says on which version). It also asks the
# provider for its settings and limits, with the token and nothing else of yours. The device's id is new for each call. Everything the run makes is in a folder of its own that only you can
# read, /var/tmp/saffron-live-<id>, which goes at the end.
#
# The program is the installed claude, or with SAFFRON_LIVE_VERSION=<v> the installed version <v> beside it; it is pinned for the run. A version
# the adapter isn't tested with (ClaudeCodeProvider.TestedVersions) runs only if you name it, SAFFRON_LIVE_ACCEPT_VERSION=<its version>, and it
# passes the app's whole preflight, before the plan and again before the calls. The preflight has no token and asks no model.
#
# To add cases, put another .json file in Cases, in the form of the ones there (CheckerCase.cs says what each field means), and run the class
# CheckerCaseTests: it fails for a case that Saffron's own rules stop, since the checker would never be asked about it.
# Needs: the .NET SDK, git and the claude CLI.
case "$-" in *x*) echo "check-checker-live: not with -x, which would show the token" >&2; exit 2 ;; esac
set -u
umask 077
ulimit -c 0

fail() { echo "check-checker-live: $*" >&2; exit 2; }

RUNS=""
MODEL=""
AGAINST=""
QUICK=0
OUT=""
while [ $# -gt 0 ]; do
  case "$1" in
    --quick) QUICK=1; shift ;;
    --runs) [ -n "${2:-}" ] || fail "--runs needs a number"; RUNS="$2"; shift 2 ;;
    --model) [ -n "${2:-}" ] || fail "--model needs a name"; MODEL="$2"; shift 2 ;;
    --against) [ -n "${2:-}" ] || fail "--against needs a folder"; AGAINST="$2"; shift 2 ;;
    -*) fail "unknown option $1" ;;
    *) [ -z "$OUT" ] || fail "one out-dir only"; OUT="$1"; shift ;;
  esac
done
[ -t 0 ] || fail "a person starts this, at a terminal: standard input isn't one"
[ -n "$RUNS" ] || { if [ "$QUICK" = 1 ]; then RUNS=1; else RUNS=5; fi; }
[[ "$RUNS" =~ ^[1-9][0-9]?$ ]] || fail "--runs takes a number from 1 to 99"
[ -n "$OUT" ] || fail "usage: check-checker-live.sh [--quick] [--runs N] [--model ALIAS] [--against FOLDER] <empty out-dir>"
[ -z "$AGAINST" ] || [ -r "$AGAINST/answers.jsonl" ] || fail "$AGAINST has no answers.jsonl of an earlier run"
[ -z "$AGAINST" ] || AGAINST="$(readlink -f "$AGAINST")"
for NAME in CLAUDE_CODE_OAUTH_TOKEN ANTHROPIC_API_KEY ANTHROPIC_AUTH_TOKEN; do
  [ -z "${!NAME+set}" ] || fail "$NAME is set: unset it first. The run uses only the token you type when it asks"
done
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
PROJECT="$REPO/tests/Saffron.Bridge.Tests"
CASES="tests/Saffron.Bridge.Tests/Checker/Cases"
TESTS="$PROJECT/bin/Debug/net11.0/Saffron.Bridge.Tests.dll"
mkdir -p "$OUT" || fail "cannot create $OUT"
OUT="$(readlink -f "$OUT")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
command -v claude > /dev/null || fail "the claude CLI is not on PATH"
if [ -n "${SAFFRON_LIVE_VERSION:-}" ]; then
  CLI_BINARY="$(dirname "$(readlink -f "$(command -v claude)")")/$SAFFRON_LIVE_VERSION"
else
  CLI_BINARY="$(readlink -f "$(command -v claude)")"
fi
[ -x "$CLI_BINARY" ] || fail "no CLI binary at $CLI_BINARY"

COMMIT="$(git -C "$REPO" rev-parse HEAD)" || fail "cannot name the commit"
TREE="$(git -C "$REPO" status --porcelain)" || fail "cannot tell whether the tree is as in the commit"
if [ -z "$TREE" ]; then CHANGED=0; else CHANGED="$(printf '%s\n' "$TREE" | wc -l)"; fi

ROOT="$(mktemp -d /var/tmp/saffron-live-XXXXXXXXXXXX)" || fail "cannot create the run's folder"
SHOWN="$(stty -g)"
TERMINAL="$(tty)" || fail "cannot name the terminal"
# What still waits at the terminal, taken without showing it until nothing comes for a while: left there, the rest of a paste would be your shell's
# next command. Each caller is a shell of its own, so that nothing keeps it.
take_rest() {
  local PART REST=""
  while PART=""; IFS= read -r -t "${1:-1}" -N 4096 PART || [ -n "$PART" ]; do REST+="$PART"; done
  printf '%s' "$REST"
}
cleanup() {
  trap '' HUP INT TERM
  stty -echo -icanon 2> /dev/null
  (take_rest 2 > /dev/null)
  stty "$SHOWN" 2> /dev/null
  rm -rf "$ROOT"
}
trap cleanup EXIT
mkdir "$ROOT/bin" "$ROOT/run" || fail "cannot create $ROOT/bin"
ln -s "$CLI_BINARY" "$ROOT/bin/claude" || fail "cannot pin the CLI"

# Built here, so that what is asked is what the commit named in the report says; the cases are held against the commit's own files, which the
# test reads from this copy. A list that the tree no longer has must not stay in the build. The build's own files keep the usual permissions.
mkdir "$ROOT/commit" && git -C "$REPO" archive "$COMMIT" "$CASES" | tar -x -C "$ROOT/commit" || fail "cannot read the commit's cases"
rm -rf "$(dirname "$TESTS")/Checker/Cases"
echo "check-checker-live: building $COMMIT"
(umask 022; dotnet build "$PROJECT" --configuration Debug --verbosity quiet) > "$OUT/build.log" 2>&1 || fail "the build failed: see $OUT/build.log"
# What changed while it was built may be in the build, and the report would name a commit that it isn't.
[ "$(git -C "$REPO" rev-parse HEAD)" = "$COMMIT" ] && [ "$(git -C "$REPO" status --porcelain)" = "$TREE" ] || fail "the commit or its files changed while they were built: start again"

export SAFFRON_LIVE_CHECKER_RUNS="$RUNS" SAFFRON_LIVE_CHECKER_QUICK="$QUICK" SAFFRON_LIVE_CHECKER_MODEL="$MODEL" SAFFRON_LIVE_CHECKER_AGAINST="$AGAINST" SAFFRON_LIVE_COMMIT="$COMMIT" SAFFRON_LIVE_CHANGED="$CHANGED" SAFFRON_LIVE_CASES="$ROOT/commit/$CASES"
export DOTNET_DbgEnableMiniDump=0 DOTNET_EnableDiagnostics=0

# One test, by the test program itself: dotnet test would start more programs, and each would have what this one is given.
run_test() {
  PATH="$ROOT/bin:$PATH" exec dotnet "$TESTS" -noLogo -noColor -method "Saffron.Bridge.Tests.Checker.LiveCheckerTests.$1"
}

(SAFFRON_LIVE_CHECKER_PLAN="$ROOT/plan.txt" run_test The_plan_is_written_before_anyone_is_asked) < /dev/null > "$OUT/plan.log" 2>&1
[ ! -f "$ROOT/refused.txt" ] || fail "$(cat "$ROOT/refused.txt")"
[ -f "$ROOT/plan.txt" ] || fail "no plan was made, and no call: see $OUT/plan.log"
echo
cat "$ROOT/plan.txt"
echo "The account whose token you type pays for them. The file of the program is $CLI_BINARY."
read -r -p "Make these calls? Type yes: " ANSWER || ANSWER=""
[ "$ANSWER" = "yes" ] || fail "no call was made"

PIN="$(cat "$ROOT/pin.txt")" || fail "cannot read which program was pinned"
ONCE="$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')"
printf '%s' "$ONCE" > "$ROOT/run/once" || fail "cannot write the one-time value"
echo "A token from claude setup-token. It is valid for a year and still works after this run."

# The tokens of this kind that people describe have 108 characters; the CLI's documentation gives no number, nor their form. So what looks odd is
# a question and never a refusal: a wrong one costs one call, since the run ends at the first refusal. A wider terminal than 80 columns wraps
# later, so a first line alone may be long too.
SHORTEST_TOKEN=100

# Prints the token that was pasted, for the caller to keep. 3: there was none. 4: it was lines that make no token. 5: it is too long. 6: it was not
# said to be the whole token.
read_token() {
  local TEXT="" REST LINE FIRST="" JOINED="" LAST="" COUNT=0 MARK=$'\e[200~' END=$'\e[201~'
  local WORD='^[A-Za-z0-9_-]+$' ONE='^sk-ant-[a-z]+[0-9]+-[A-Za-z0-9_-]+$' ODD=""
  # Without lines of the terminal's own, which it cuts at 4,095 characters.
  stty -echo -icanon
  printf 'Paste it and press Enter (nothing is shown): ' >&2
  # By count and never by line: from a terminal, bash's read takes more than the line, and what it took is lost. It goes on until a line's end is the
  # last thing there, which is your Enter, and until the end of a paste that said where it begins.
  while [ "${TEXT: -1}" != $'\n' ] || [[ "$TEXT" == *"$MARK"* && "$TEXT" != *"$END"* ]]; do
    IFS= read -r -N 1 LINE || return 3
    REST="$(take_rest; printf .)"
    TEXT+="$LINE${REST%.}"
  done
  echo >&2
  TEXT="${TEXT//"$MARK"/}"; TEXT="${TEXT//"$END"/}"; TEXT="${TEXT//$'\r'/$'\n'}"
  [ "${#TEXT}" -le 8192 ] || return 5
  # Cut here and not by a here-document, which bash may keep in a file.
  TEXT+=$'\n'
  while [ -n "$TEXT" ]; do
    LINE="${TEXT%%$'\n'*}"; TEXT="${TEXT#*$'\n'}"
    LINE="${LINE#"${LINE%%[![:space:]]*}"}"; LINE="${LINE%"${LINE##*[![:space:]]}"}"
    [ -n "$LINE" ] || continue
    COUNT=$((COUNT + 1))
    # Lines that a terminal wrapped are all as long as the first, but for the last.
    [ "$COUNT" -ne 1 ] || FIRST="$LINE"
    [ "$COUNT" -le 2 ] || [ "${#LAST}" -eq "${#FIRST}" ] || return 4
    LAST="$LINE"; JOINED+="$LINE"
  done
  [ "$COUNT" -gt 0 ] || return 3
  if [ "$COUNT" -gt 1 ]; then
    [ "${#LAST}" -le "${#FIRST}" ] && [[ "$JOINED" =~ $WORD && "$JOINED" != *sk-ant-*sk-ant-* ]] || return 4
    ODD+="That was $COUNT lines, put together. "
  fi
  [[ "$JOINED" =~ $ONE && "$JOINED" != *sk-ant-*sk-ant-* ]] || ODD+="It doesn't look like sk-ant-oat01-... "
  if [ -n "$ODD" ] || [ "${#JOINED}" -lt "$SHORTEST_TOKEN" ]; then
    # Still without showing it: the rest of a slow paste may come now, which is then no yes.
    stty icanon
    IFS= read -r -p "${ODD}This is ${#JOINED} characters. Is that the whole token? Type yes (nothing is shown): " LINE || return 6
    stty -icanon
    echo >&2
    [ "$LINE" = "yes" ] || return 6
  else
    echo "Read a token of ${#JOINED} characters." >&2
  fi
  printf '%s' "$JOINED"
}
# In a shell of its own that becomes the test: this script never holds the token.
# Ctrl+C, or closing the terminal's window, ends the test, which then writes a report of what came. This script waits for that, and only then clears up.
trap : HUP INT TERM
(
  set +a
  # A name that your shell exports would carry what is put in it on to each program started here.
  unset TYPED TEXT REST PART LINE FIRST JOINED LAST COUNT MARK END WORD ONE ODD
  TYPED="$(read_token)" || exit
  CLAUDE_CODE_OAUTH_TOKEN="$TYPED" SAFFRON_LIVE_PROGRESS="$TERMINAL" SAFFRON_LIVE_CHECKER_ONCE="$ONCE" SAFFRON_LIVE_ROOT="$ROOT/run" SAFFRON_LIVE_CHECKER_REPORT="$OUT" \
    SAFFRON_LIVE_PIN="$PIN" run_test The_checker_answers_its_cases_as_AC_20_asks < /dev/null > "$OUT/test.log" 2>&1
)
STATUS=$?
trap - HUP INT TERM
echo
if [ ! -f "$OUT/test.log" ]; then
  case "$STATUS" in
    4) fail "Those lines make no one token. No call was made." ;;
    5) fail "That is too long for a token. No call was made." ;;
    6) fail "You didn't say yes. No call was made." ;;
    *) fail "no token, so no call was made" ;;
  esac
fi
[ -f "$OUT/report.md" ] || ! grep -q "can't be a token" "$OUT/test.log" || fail "What you typed can't be a token. No call was made."
[ -f "$OUT/report.md" ] || fail "no report was written: see $OUT/test.log"
sed '/^## By list/,$d' "$OUT/report.md"
echo "check-checker-live: the whole report is $OUT/report.md"
exit "$STATUS"
