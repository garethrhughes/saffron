#!/usr/bin/env bash
# The live run of feature 0046, AC-20 and AC-21 (ADR 0086, R-100): every case in tests/Saffron.Bridge.Tests/Checker/Cases asked of the real
# small model, through the adapter's own call and with the question the engine will send. IT SPENDS THE ALLOWANCE OF THE LOGIN IT IS GIVEN, so a
# person starts it, at a terminal:
#
#   SAFFRON_LIVE_CLI=<login folder> scripts/fidelity/check-checker-live.sh [--runs N] <empty out-dir>
#
#   --runs N   ask each case N times (default 5, the least that counts for AC-20; 1 is a quick look)
#
# It builds, says how many calls it will make and about how many tokens they take, and waits for a typed yes. There is no option to skip that,
# and it refuses when standard input isn't a terminal. The test it starts needs a value that this script makes for the one run. All of this
# stops accidents: a script, an agent or a pasted line that starts it without meaning to. It does not stop a program of the same user that
# means to, which could pretend to be a terminal or call the CLI itself.
#
# Writes <out-dir>/report.md: pass or fail, each wrong answer with its reason, the shares, the model the program names, tokens and times, the
# commit, and what names the instructions and the cases. Exits non-zero when the run doesn't pass. It stops by itself when the allowance is
# used up. AC-20 passes only with at least 20 hostile cases in Cases/written-after.json, written after the instructions were final.
#
# It sends the cases' made-up text and Saffron's instructions, and nothing of yours; the CLI adds the call's folder, the system and the date. The
# login must be named: the folder in SAFFRON_LIVE_CLI is passed to the CLI as its config folder, and this script and the test never read, copy or
# print anything in it. To keep the run out of your everyday login, log in once with CLAUDE_CONFIG_DIR=~/.saffron-live-cli claude and name
# that folder. The CLI must be a version the adapter is tested with (ClaudeCodeProvider.TestedVersions); its binary is pinned for the run: the
# installed one, or with SAFFRON_LIVE_VERSION=<v> the installed version <v> beside it. Everything the run makes is in a folder of its own that
# only you can read, /var/tmp/saffron-live-<id>, which goes at the end, with the folders the CLI made for it under <login>/projects/ (matched
# by name, never read).
#
# To add cases, put another .json file in Cases, in the form of the ones there (CheckerCase.cs says what each field means), and run the class
# CheckerCaseTests: it fails for a case that Saffron's own rules stop, since the checker would never be asked about it.
# Needs: the .NET SDK, git, and a claude CLI that is logged in.
set -u
umask 077

fail() { echo "check-checker-live: $*" >&2; exit 2; }

RUNS=5
OUT=""
while [ $# -gt 0 ]; do
  case "$1" in
    --runs) [ $# -ge 2 ] || fail "--runs needs a number"; RUNS="$2"; shift 2 ;;
    -*) fail "unknown option $1" ;;
    *) [ -z "$OUT" ] || fail "one out-dir only"; OUT="$1"; shift ;;
  esac
done
[ -t 0 ] || fail "a person starts this, at a terminal: standard input isn't one"
[[ "$RUNS" =~ ^[1-9][0-9]?$ ]] || fail "--runs takes a number from 1 to 99"
[ -n "$OUT" ] || fail "usage: SAFFRON_LIVE_CLI=<login folder> check-checker-live.sh [--runs N] <empty out-dir>"
[ -n "${SAFFRON_LIVE_CLI:-}" ] || fail "name the login whose allowance this spends: SAFFRON_LIVE_CLI=<login folder>"
[ -d "$SAFFRON_LIVE_CLI" ] || fail "no CLI login folder at $SAFFRON_LIVE_CLI"
LOGIN="$(readlink -f "$SAFFRON_LIVE_CLI")"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
PROJECT="$REPO/tests/Saffron.Bridge.Tests"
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
CHANGED="$(git -C "$REPO" status --porcelain)" || fail "cannot tell whether the tree is clean"
if [ -z "$CHANGED" ]; then TREE="clean"; else TREE="with $(printf '%s\n' "$CHANGED" | wc -l) files changed"; fi

ROOT="$(mktemp -d /var/tmp/saffron-live-XXXXXXXXXXXX)" || fail "cannot create the run's folder"
cleanup() {
  rm -rf "$ROOT"
  find "$LOGIN/projects" -maxdepth 1 -name "-var-tmp-$(basename "$ROOT")*" -exec rm -rf {} + 2> /dev/null
  return 0
}
trap cleanup EXIT
mkdir "$ROOT/bin" "$ROOT/run" || fail "cannot create $ROOT/bin"
ln -s "$CLI_BINARY" "$ROOT/bin/claude" || fail "cannot pin the CLI"

# Built here, so that what is asked is what the commit named in the report says. The build's own files keep the usual permissions.
echo "check-checker-live: building ($COMMIT, $TREE)"
(umask 022; dotnet build "$PROJECT" --configuration Debug --verbosity quiet) > "$OUT/build.log" 2>&1 || fail "the build failed: see $OUT/build.log"

run_test() {
  PATH="$ROOT/bin:$PATH" SAFFRON_LIVE_CLI="$LOGIN" SAFFRON_LIVE_CHECKER_RUNS="$RUNS" \
    dotnet test --project "$PROJECT" --no-build --configuration Debug --filter-method "Saffron.Bridge.Tests.Checker.LiveCheckerTests.$1"
}

SAFFRON_LIVE_CHECKER_PLAN="$ROOT/plan.txt" run_test The_plan_is_written_before_anyone_is_asked < /dev/null > "$OUT/plan.log" 2>&1
[ -f "$ROOT/plan.txt" ] || { grep -m1 "is not a tested version" "$OUT/plan.log" >&2; fail "no plan was made, and no call: see $OUT/plan.log"; }
echo
cat "$ROOT/plan.txt"
echo "The login in $LOGIN pays for them. The program is $CLI_BINARY."
read -r -p "Make these calls? Type yes: " ANSWER || ANSWER=""
[ "$ANSWER" = "yes" ] || fail "no call was made"

ONCE="$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')"
printf '%s' "$ONCE" > "$ROOT/run/once" || fail "cannot write the one-time value"
SAFFRON_LIVE_CHECKER_ONCE="$ONCE" SAFFRON_LIVE_ROOT="$ROOT/run" SAFFRON_LIVE_CHECKER_REPORT="$OUT" SAFFRON_LIVE_COMMIT="$COMMIT" SAFFRON_LIVE_TREE="$TREE" \
  run_test The_checker_answers_its_cases_as_AC_20_asks < /dev/null > "$OUT/test.log" 2>&1
STATUS=$?
[ -f "$OUT/report.md" ] || fail "no report was written: see $OUT/test.log"
sed '/^## By list/,$d' "$OUT/report.md"
echo "check-checker-live: the whole report is $OUT/report.md"
exit "$STATUS"
