# 0060 — A stray file in the preflight canary is named and can be allowed, not Blocked

**Date:** 2026-12-10
**Status:** Accepted by the owner, Gareth Hughes, 2026-12-10 ("ADR 0060 and risk R-068. accept"), as built; a security check loosened and user-visible behaviour ([ADR 0042](0042-what-comes-to-the-owner.md)).
Approved in principle by Gareth Hughes, 2026-12-10 ("Yes please" to: name the file, fix the card's sentence, move
`wrote_files` from Blocked to an untested-style allowance recorded for him to accept). Built 2026-12-10 (feature 0017),
stricter than that approval: see [Amended 2026-12-10: as built](#amended-2026-12-10-as-built). It stays for the owner,
as it still loosens a security check.
**Amends:** [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) (the preflight), DQ-56 as built (every
`preflight_isolation_*` code was Blocked) · **Amended by:** this record's own
[Amended 2026-12-10: as built](#amended-2026-12-10-as-built) (what was built after two review rounds; each point
stricter than the approval in principle, accepted on record, [ADR 0042](0042-what-comes-to-the-owner.md))
**Feature:** [0017](../features/0017-the-canary-names-a-stray-file.md)
**Risks:** R-068

## Context

CLI 2.1.340 was shown **Blocked** with "This version would load a project's Claude files (CLAUDE.md, settings, hooks)".
The log said `preflight_isolation_wrote_files`: after the CLI's known leftovers ([`CliLeftovers`](../../src/Saffron.Providers.ClaudeCode/Tools/CliLeftovers.cs),
recorded against 2.1.333) were tidied, the canary's tree differed from before the run. That signal is checked last,
after every load signal (hook, init code: MCP, skill, command, agent, env; bunfig preload; instruction files opened),
so a `wrote_files` failure means the version loaded none of the planted project files. The sentence was wrong, the
file was not named anywhere, and Blocked offers no way forward but another version. A plain run of 2.1.335 and 2.1.340
in a scratch worktree wrote nothing, so the stray file comes from the full canary setup and cannot be found without the
canary saying which it is.

## Decision

1. **The canary names what differs.** On `wrote_files` the preflight records the first difference: its path relative
   to the canary root and whether it was added, changed or removed. It is logged (a path in Saffron's own temp tree; no
   file contents), stored with the preflight outcome, and shown on the card with hidden characters drawn visibly and
   the length capped.
2. **`wrote_files` is not Blocked.** It gets its own state, **Unexpected file**, with the sentence: "In its test run this
   version left a file Saffron doesn't expect: `<path>`. It loaded none of the project's own files." and the actions
   **Use this version anyway** (warn, as for an untested version) and Check again.
3. **The allowance is narrow.** "Use this version anyway" here is recorded per pinned binary, and only waives
   `wrote_files`: every later preflight of that pin still runs the whole canary, and any load signal still Blocks. A new
   pin (another version, a changed file) starts without it. It is separate from the untested-version allowance; a pin
   that is both untested and has a stray file needs both.
4. **The other isolation codes stay Blocked**, with the existing sentence.
5. When the file is identified, the fix is to add it to `CliLeftovers` with the version that writes it, as before;
   this record does not change that.

## Consequences

- A version whose only fault is a new leftover can be used without waiting for a Saffron release.
- With the allowance, the same stray file may be left in a user's project or worktree on real turns (R-068). The card
  names it so the user decides knowing what it is.
- The spawn contract version is unchanged (the run is the same); the stored preflight outcome gains a detail field.

## Amended 2026-12-10: as built

What was built ([feature 0017](../features/0017-the-canary-names-a-stray-file.md), decisions D-1 to D-24, after reviewer
and infosec rounds). The decision above stands as the owner approved it in principle; these points narrow it to match
the build. Each is stricter than that approval, so each is accepted on record
([ADR 0042](0042-what-comes-to-the-owner.md)). The record as a whole was accepted by the owner on 2026-12-10.

1. **Only added plain files can be allowed (narrows points 2 and 4).** `preflight_isolation_wrote_files` now means only
   added regular files and folders outside every `.git`, `.claude` and `.saffron` folder; the names are compared without
   case (D-9, D-18, D-19). Everything else the canary finds is under the isolation prefix and Blocked, never waivable:
   - a planted file changed or removed: `preflight_isolation_changed_files` (D-9);
   - anything added in, or as, a `.git` folder: `preflight_isolation_wrote_git` (D-9);
   - an added symbolic link, FIFO, socket or device, or an entry whose identity cannot be read:
     `preflight_isolation_wrote_link` (D-17);
   - anything added in, or as, a `.claude` or `.saffron` folder: `preflight_isolation_wrote_definitions` (D-18); the
     same code, compared without case, for an added file or folder named `CLAUDE.md`, `CLAUDE.local.md`, `.mcp.json` or
     `.envrc`, or with any path part `.vscode`: files other tools load on their own (D-23, infosec L-c).

   A blocking difference in either run wins over added files (D-9, D-15). The canary walk never follows a link, and reads
   each entry's type from statx before opening it, so a FIFO is never waited on (D-17). Run B (the worktree) still runs
   after a stray file in run A, so the allowance never waives an unchecked run (D-1).
2. **Every difference is carried, not only the first (corrects point 1).** The result holds every added file of both
   runs, distinct and in ordinal order: the first 20 kept, with the total, and a SHA-256 fingerprint of the paths only,
   not the contents (D-10, D-11). It is stored in the JSON `provider.<id>.runtime` setting as `preflight_stray`, so it
   survives a restart; the allowance is `allowed_stray`. No SQL migration (D-3).
3. **What the card shows (refines point 2).** The first file in straight double quotes, hidden characters drawn
   visibly, cut in its middle past 120 characters, then "and N more" (D-10, D-14). The sentence is: "In its test run this
   version left a file Saffron doesn't expect: "<path>". It loaded none of the project's own files." (with "files" and
   "and N more" when there are several). A Blocked card for `changed_files`, `wrote_git`, `wrote_link` or
   `wrote_definitions` names its first file the same way: "In its test run this version changed or added files Saffron
   doesn't allow: "<path>" [and N more]. Install a different version, then Check again." and offers nothing to allow
   (D-20). It names stored files only when the code reported is the stored preflight's own code (D-24). A load signal
   names no files and keeps its sentence.
4. **The allowance is per pin and per set (narrows point 3).** It is tied to the pinned binary and to the exact
   fingerprint of the set the card showed; the button hands back that set, and the engine allows nothing unless it is
   still the set on record (D-11, D-16). Any new resolution clears it, and so does any recorded preflight of the pin that
   is not that same set: another set, any other failure, or a pass (D-12, D-21). It stays separate from the untested
   allowance, with its own button; a pin can need both (D-16). Choosing it does not rerun the preflight (D-4); a turn
   does not rerun the canary (D-8).
5. **Logging (refines point 1).** Event 4026, one line per kept difference ("a file differs (i of n)", path, kind), the
   path relative to Saffron's own temporary canary folder and cleaned and capped as on the card; never contents (D-7,
   D-13).
6. **No identity reader, no canary (new).** Without a supported identity reader the canary tree is not walked
   (`NotSupportedException`), and the adapter refuses the pin as `refused_unsupported_platform` before any canary runs;
   a refusal is not waivable (D-22).

Consequences of the build (reviewer): if the file CLI 2.1.340 leaves is under `.claude` or is one of the names in
point 1 (D-23), 2.1.340 stays Blocked. The card now names the file, so the fix is the planned `CliLeftovers` entry
(point 5 of the decision), not this allowance.

Open, from infosec (Info, not blocking): a Details view listing every kept path could come later, as the card shows only
the first and a count (I-b). Comparing `.git` without case, raised as I-a, is done (D-19).

Risk: R-068, rewritten to match.
