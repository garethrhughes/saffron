# 0045 — Git older than 2.35.2 asks: "Use this git anyway"

**Date:** 2026-12-03
**Status:** Accepted on record (ADR 0042): the behaviour is the owner's ([review of 2026-12-03](owner-review-2026-12-03.md),
item 2, R-051); this records how it is built
**Decided by:** Claude (developer agent)
**Amends:** [0028](0028-saffron-runs-git-against-untrusted-repositories.md) (a git below the floor was refused outright)

## Decision

1. **Git 2.35.2 or newer runs with no prompt.** 2.35.2 fixed CVE-2022-24765: a repository owned by someone else
   could make git run commands as the user (`safe.directory`).
2. **An older git, or one whose version Saffron cannot read,** is `Unconfirmed`: no git work runs, and Settings' Git
   line shows a warning (Older than 2.35.2 / Version not known) with the reason, that some systems backport the fix
   (Ubuntu 22.04's 2.34.1 has it), and **Use this git anyway**. A git that does not answer `--version` at all is
   still refused.
3. **The choice is per git binary.** It is the setting `git.consent`: the resolved path, the version text and the
   SHA-256 of the file. Another path, version or file (an upgrade) asks again. A git chosen this way says so on its
   line ("older than 2.35.2, chosen by you"). The log records the code and the version, never a path (event 1022).
4. **No frame exists for it.** It reuses the layout of the CLI's untested-version card
   ([0020](0020-slice-2a-spawn-contract-pin-and-preflight.md), point 6): status mark, sentence, a warning ghost
   button beside Check again. Not checked against a frame; a design gap for the designer.

## Consequences

- R-051's version gate is built; the claim that snapshot safety is proven on git 2.53.0 only is unchanged.
- Tests: `GitPinTests`, `GitCardTests` (consent, a different binary asks again, restart), `GitLineTests`.
