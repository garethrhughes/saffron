# 0042 — What comes to the owner, and what Claude decides on record

**Date:** 2026-12-03
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-12-03: "I'm okay with that, lets proceed with these changes"
**Amends:** the "taken on the owner's behalf, pending review" convention of features 0002 to 0006 and
ADRs 0020 to 0041

## Context

Each slice-2 part left its decisions "pending the owner's review": about a hundred items, from ADRs to
departures. Reviewing them one by one, and checking every result by hand, does not scale.

## Decision

> Claude decides routine matters and records them as **accepted on record**: still reversible, but no
> longer waiting. Only these come to the owner:
> 1. **security exceptions**: a known risk left open, or a reviewer's or infosec's finding not fixed;
> 2. **changes to a settled decision**: anything that amends or supersedes an Accepted ADR or a line
>    under "Settled decisions" in `AGENTS.md`;
> 3. **what users see or what leaves the machine**: user-visible behaviour or policy that the design
>    does not already settle, and any new data, party or network call.

The ones that come to the owner go on one page with a recommendation each, so they can be answered in
one pass. Each record says which of the two it is: "accepted on record (ADR 0042)", or "for the owner".

## Consequences

- **Positive:** the review backlog shrinks to the items that need the owner's judgement.
- **Negative:** Claude's routine choices take effect without a review. Each one stays visible in its
  record and can be reversed.
- Manual checks are automated where possible: a live end-to-end drive of the app, and a nightly run
  on the owner's machine that reports failures as GitHub issues. Only what a machine can't judge goes
  to the owner.
