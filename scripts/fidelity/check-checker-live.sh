#!/usr/bin/env bash
# The live run of feature 0046, AC-20 and AC-21 (ADR 0086, R-100): every case in tests/Saffron.Bridge.Tests/Checker/Cases asked of the real
# small model, through the adapter's own call and with the question the engine will send. IT SPENDS THE ALLOWANCE OF THE LOGIN IT USES, so it
# is started by hand, by the owner or with their yes. It says how many calls it will make and asks before the first.
#
#   scripts/fidelity/check-checker-live.sh [--runs N] [--yes] <empty out-dir>
#
#   --runs N   ask each case N times (default 5, the least that counts for AC-20; 1 is a quick look)
#   --yes      don't ask before the first call
#
# Writes <out-dir>/report.md: pass or fail, each wrong answer with its reason, the shares, the model the program names, tokens and times. Exits
# non-zero when the run doesn't pass. It stops by itself when the allowance is used up.
#
# It sends the cases' made-up text and Saffron's instructions, and nothing of yours. The CLI uses its existing login: the folder in
# SAFFRON_LIVE_CLI (default ~/.claude) is passed to it as its config folder, and this script and the test never read, copy or print anything
# in it. To keep the run's leftovers out of your own login, log in once with CLAUDE_CONFIG_DIR=~/.saffron-live-cli claude and run with
# SAFFRON_LIVE_CLI=~/.saffron-live-cli. The CLI's binary is pinned for the run, as check-live.sh does: the installed one, or with
# SAFFRON_LIVE_VERSION=<v> the installed version <v> beside it. Everything the run makes is under /var/tmp/saffron-live-<id>, which goes at
# the end, with the folders the CLI made for it under <login>/projects/ (matched by name, never read).
#
# To add cases, put another .json file in Cases, in the form of the two that are there (CheckerCase.cs says what each field means), build, and
# run the class CheckerCaseTests: it fails for a case that Saffron's own rules stop, since the checker would never be asked about it.
# Needs: a Debug build of tests/Saffron.Bridge.Tests, the claude CLI logged in, python3.
set -u

fail() { echo "check-checker-live: $*" >&2; exit 2; }

RUNS=5
YES=0
OUT=""
while [ $# -gt 0 ]; do
  case "$1" in
    --runs) [ $# -ge 2 ] || fail "--runs needs a number"; RUNS="$2"; shift 2 ;;
    --yes) YES=1; shift ;;
    -*) fail "unknown option $1" ;;
    *) [ -z "$OUT" ] || fail "one out-dir only"; OUT="$1"; shift ;;
  esac
done
[[ "$RUNS" =~ ^[1-9][0-9]?$ ]] || fail "--runs takes a number from 1 to 99"
[ -n "$OUT" ] || fail "usage: check-checker-live.sh [--runs N] [--yes] <empty out-dir>"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$OUT" || fail "cannot create $OUT"
OUT="$(readlink -f "$OUT")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
LOGIN="${SAFFRON_LIVE_CLI:-$HOME/.claude}"
[ -d "$LOGIN" ] || fail "no CLI login folder at $LOGIN"
LOGIN="$(readlink -f "$LOGIN")"
command -v claude > /dev/null || fail "the claude CLI is not on PATH"
if [ -n "${SAFFRON_LIVE_VERSION:-}" ]; then
  CLI_BINARY="$(dirname "$(readlink -f "$(command -v claude)")")/$SAFFRON_LIVE_VERSION"
else
  CLI_BINARY="$(readlink -f "$(command -v claude)")"
fi
[ -x "$CLI_BINARY" ] || fail "no CLI binary at $CLI_BINARY"
PROJECT="$REPO/tests/Saffron.Bridge.Tests"
BUILT="$PROJECT/bin/Debug/net11.0/Checker/Cases"
[ -d "$BUILT" ] || fail "build tests/Saffron.Bridge.Tests in Debug first"

# The cases the build has are the ones that are asked, so they are what is counted.
COUNT="$(python3 -I -c 'import glob, json, sys; print(sum(len(json.load(open(f, encoding="utf-8"))) for f in glob.glob(sys.argv[1] + "/*.json")))' "$BUILT")" || fail "a case file can't be read"
CALLS=$((COUNT * RUNS))
echo "check-checker-live: $COUNT cases, $RUNS times each: $CALLS calls of the small model, 4 at a time,"
echo "  with the login in $LOGIN and the program $CLI_BINARY."
if [ "$YES" -ne 1 ]; then
  read -r -p "Make these $CALLS calls? Type yes: " ANSWER || ANSWER=""
  [ "$ANSWER" = "yes" ] || fail "no call was made"
fi

ID="$(date +%Y%m%d%H%M%S)$(od -An -N3 -tx1 /dev/urandom | tr -d ' \n')"
ROOT="/var/tmp/saffron-live-$ID"
cleanup() {
  rm -rf "$ROOT"
  find "$LOGIN/projects" -maxdepth 1 -name "-var-tmp-saffron-live-$ID*" -exec rm -rf {} + 2> /dev/null
  return 0
}
trap cleanup EXIT
mkdir -p "$ROOT/bin" || fail "cannot create $ROOT"
ln -s "$CLI_BINARY" "$ROOT/bin/claude" || fail "cannot pin the CLI"

PATH="$ROOT/bin:$PATH" SAFFRON_LIVE_CLI="$LOGIN" SAFFRON_LIVE_ROOT="$ROOT/run" SAFFRON_LIVE_CHECKER_REPORT="$OUT" SAFFRON_LIVE_CHECKER_RUNS="$RUNS" \
  dotnet test --project "$PROJECT" --no-build --configuration Debug --filter-class Saffron.Bridge.Tests.Checker.LiveCheckerTests > "$OUT/test.log" 2>&1
STATUS=$?
[ -f "$OUT/report.md" ] || fail "no report was written: see $OUT/test.log"
head -30 "$OUT/report.md"
echo "check-checker-live: the whole report is $OUT/report.md"
exit "$STATUS"
