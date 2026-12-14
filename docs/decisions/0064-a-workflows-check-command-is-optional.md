# 0064 — A workflow's check command is optional

**Date:** 2026-12-14
**Status:** Accepted. Point 1 is Gareth Hughes's, 2026-12-14: "Yes, make it optional". Points 2 to 4 are accepted on
record ([ADR 0042](0042-what-comes-to-the-owner.md)).
**Related:** [ADR 0058](0058-slice-4bs-decisions.md) (`run` and `.saffron/commands.yml`),
[ADR 0061](0061-slice-4cs-decisions.md) (the Feature cycle), [ADR 0063](0063-slice-5-in-four-parts.md).

## Context

Both shipped workflows, Build with review and Feature cycle, run `project.commands.check`. A project with no
`.saffron/commands.yml`, or none with a `check` entry, could not choose either: they were greyed out in the
new-thread menu, apparently with no reason shown and no way to fix it there. The owner found this on first use:
"This seems like it's getting hard to use".

The check exists because it is the one answer in the loop that a model cannot argue with: the tests ran and passed.
It stays the better path; it is no longer the only one.

## Decision

1. **A `run` step can be optional.** `run: project.commands.check` with `optional: true`, in a project whose
   commands file is missing or has no such name, does not run. It is skipped, so `check is skipped` holds, and its
   one line says why: "No check command; no tests ran." Without `optional`, a missing command still makes the
   workflow unusable, as now.
2. **The shipped workflows mark their check optional** and accept a skipped check where they asked for a passing one
   (`any: [check.exit_code == 0, check is skipped]`). Their agents are told when no tests ran, and so are the strip,
   the stage list, the report and the run's headline (", no tests ran"). Their descriptions say a check command is recommended, not needed.
3. **A workflow that cannot be chosen says why in the menu**, with the problem's one line. Nothing is greyed out
   silently.
4. **The Scratchpad is unchanged.** A workflow naming a project command, optional or not, still cannot be chosen
   in a thread with no project ([ADR 0058](0058-slice-4bs-decisions.md) point 6): there is no diff to review there.
5. **Offering a check command found in the repository** (`dotnet test`, `npm test`, `cargo test`, `make check`) is
   not part of this; it was proposed and not taken up.

## Consequences

- Both shipped workflows work in any project the moment it is added. Without a check command the review alone
  decides, and every place that shows the run says that no tests ran.
- The workflow format gains one key. The workflow skill's `format.md` and its drift tests follow.
- The menu's reason line is a new look for the designer.
