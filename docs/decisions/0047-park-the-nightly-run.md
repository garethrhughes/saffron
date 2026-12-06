# 0047 — Park the nightly run

**Date:** 2026-12-06
**Status:** Accepted (the owner, 2026-12-06: "we'll park the nightly build entirely for now, clear it up")
**Decided by:** Gareth Hughes
**Amends:** [0043](0043-live-checks-and-the-nightly-run.md), point 4 (the nightly run)

## Decision

The nightly run is parked. The systemd user timer is removed from the owner's machine, and `scripts/dev/nightly.sh`,
`install-nightly.sh` and `uninstall-nightly.sh` are deleted (they stay in git history). The one `nightly` issue (#13,
from the only run, 2026-12-06) is closed without being investigated.

The live checks stay: `scripts/fidelity/check-live.sh` is run by hand, as before 0043's point 4. The rest of 0043 (the
live fixture, where a live run may run, what a live check is, the AT-SPI correction) is unchanged.

## Later

When it comes back, the nightly run is a scheduled GitHub Actions workflow on the owner's own self-hosted runner, the
one Squirrel Notes uses, not a timer on a dev machine. That is a new record when it is built.

## Consequences

- No machine checks M-A to M-D every night; they are checked when someone runs `check-live.sh`.
- The failures the only run reported (M-D3 and M-D4, thread deletion's snapshot and worktree clean-up) were not looked
  into. A hand run of `check-live.sh` will show whether they are real.
