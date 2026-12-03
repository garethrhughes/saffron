#!/usr/bin/env bash
# The nightly run: AGENTS.md's local check set and the live checks (scripts/fidelity/check-live.sh) on a clean throwaway
# clone of main, never on a working tree anyone uses. Run by the systemd user timer scripts/dev/install-nightly.sh sets up,
# or by hand.
#
#   scripts/dev/nightly.sh
#
# Then, on GitHub (the gh CLI's own login), one issue labelled nightly on garethrhughes/saffron:
#   a failure opens it, or updates it (its body, and a comment) when one is open
#   a pass closes the open one with a comment
# The repository is public, so the issue says only which steps and checks failed, the commit and the CLI version: never
# a path, a user name, a command, task text, a log line or file contents. Everything else stays in the local log folder.
#
# Writes ${XDG_STATE_HOME:-~/.local/state}/saffron-nightly/<stamp>/ (a log per step, the live report and its
# screenshots, summary.md) and keeps the newest 14. The clone, /var/tmp/saffron-nightly-<stamp>, is deleted afterwards.
# Environment:
#   NIGHTLY_REMOTE   the repository to clone (default https://github.com/garethrhughes/saffron.git)
#   NIGHTLY_BRANCH   the branch to clone (default main)
#   NIGHTLY_ISSUES   the GitHub repository for the issue (default garethrhughes/saffron)
#   NIGHTLY_STEPS    the steps to run (default: restore build test format privacy geometry live)
#   NIGHTLY_DRY_RUN  1 prints the issue action and its text instead of calling GitHub
set -u

fail() { echo "nightly: $*" >&2; exit 2; }

REMOTE="${NIGHTLY_REMOTE:-https://github.com/garethrhughes/saffron.git}"
BRANCH="${NIGHTLY_BRANCH:-main}"
ISSUES="${NIGHTLY_ISSUES:-garethrhughes/saffron}"
STEPS="${NIGHTLY_STEPS:-restore build test format privacy geometry live}"
LABEL="nightly"
TITLE="Nightly checks failing"
STAMP="$(date +%Y%m%d-%H%M%S)"
STATE_HOME="${XDG_STATE_HOME:-$HOME/.local/state}"
LOGS="$STATE_HOME/saffron-nightly/$STAMP"
CLONE="/var/tmp/saffron-nightly-$STAMP"
for tool in git dotnet node python3 gh flock; do
  command -v "$tool" > /dev/null || fail "$tool is not on PATH"
done
mkdir -p "$LOGS" || fail "cannot create the log folder"

# One run at a time: a run still going when the timer fires again is left to finish.
exec 9> "$STATE_HOME/saffron-nightly/lock"
flock -n 9 || fail "another nightly run is still going"

cleanup() {
  rm -rf "$CLONE"
  # The newest 14 runs' logs are kept.
  ls -1d "$STATE_HOME/saffron-nightly"/2* 2> /dev/null | sort | head -n -14 | xargs -r rm -rf
  return 0
}
trap cleanup EXIT

git clone --quiet --branch "$BRANCH" --single-branch "$REMOTE" "$CLONE" > "$LOGS/clone.log" 2>&1 || fail "the clone failed (see $LOGS/clone.log)"
COMMIT="$(git -C "$CLONE" rev-parse --short HEAD)"
CLI="$(claude --version 2> /dev/null | cut -d' ' -f1)"
R="$CLONE"
FAILED=()
LIVE_FAILED=""

step() {
  local name="$1"
  shift
  case " $STEPS " in *" $name "*) ;; *) return 0 ;; esac
  echo "nightly: $name"
  if ! "$@" > "$LOGS/$name.log" 2>&1; then
    FAILED+=("$name")
  fi
  return 0
}

step restore dotnet restore "$R/Saffron.slnx" --locked-mode
step build dotnet build "$R/Saffron.slnx" --no-restore
step test dotnet test --solution "$R/Saffron.slnx" --no-build
step format dotnet format "$R/Saffron.slnx" --verify-no-changes --no-restore
step privacy node --test "$R/scripts/__tests__/privacy-screening.test.mjs"
step geometry "$R/scripts/fidelity/check-geometry.sh" "$LOGS/geometry"
step live "$R/scripts/fidelity/check-live.sh" "$LOGS/live"

# The live checks that failed, by id and name only: the names are fixed strings in the scripts, the evidence is not sent.
if [ -f "$LOGS/live/report.md" ]; then
  LIVE_FAILED="$(awk -F' \\| ' '$3 == "fail" { sub(/^\| /, "", $1); print "- " $1 ": " $2 }' "$LOGS/live/report.md")"
fi

# Whatever reaches GitHub goes through this: no home folder, user name or throwaway path, whatever a step printed.
scrub() {
  sed -e "s|$HOME|~|g" -e "s|/var/tmp/saffron-[A-Za-z0-9._-]*|<tmp>|g" -e "s|$(id -un)|<user>|g" -e "s|$(hostname)|<host>|g"
}

{
  echo "# Nightly $(date +%Y-%m-%d)"
  echo
  echo "Commit $COMMIT on $BRANCH, Claude Code $CLI."
  echo
  if [ ${#FAILED[@]} -eq 0 ]; then
    echo "Every step passed: $STEPS."
  else
    echo "Failed steps: ${FAILED[*]}."
    if [ -n "$LIVE_FAILED" ]; then
      echo
      echo "Live checks that failed:"
      echo "$LIVE_FAILED"
    fi
    echo
    echo "The logs, the live report and its screenshots are on the machine that ran it, in the nightly log folder for this run."
  fi
} | scrub > "$LOGS/summary.md"
cat "$LOGS/summary.md"

gh_or_print() {
  if [ "${NIGHTLY_DRY_RUN:-}" = "1" ]; then
    echo "nightly (dry run): gh $*"
    return 0
  fi
  gh "$@" > /dev/null
}

if [ "${NIGHTLY_DRY_RUN:-}" = "1" ]; then
  OPEN=""
else
  OPEN="$(gh issue list -R "$ISSUES" --label "$LABEL" --state open --json number --jq '.[0].number' 2> "$LOGS/gh.log")" ||
    fail "gh could not list the issues (see $LOGS/gh.log)"
fi
if [ ${#FAILED[@]} -eq 0 ]; then
  if [ -n "$OPEN" ]; then
    gh_or_print issue close "$OPEN" -R "$ISSUES" --comment "$(cat "$LOGS/summary.md")"
  fi
  exit 0
fi
if [ -n "$OPEN" ]; then
  gh_or_print issue edit "$OPEN" -R "$ISSUES" --body-file "$LOGS/summary.md"
  gh_or_print issue comment "$OPEN" -R "$ISSUES" --body-file "$LOGS/summary.md"
else
  gh_or_print label create "$LABEL" -R "$ISSUES" --color "d93f0b" --description "The nightly checks" --force
  gh_or_print issue create -R "$ISSUES" --title "$TITLE" --label "$LABEL" --body-file "$LOGS/summary.md"
fi
exit 1
