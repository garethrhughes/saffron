# 0050 — The skills manager comes forward from slice 8

**Date:** 2026-12-07
**Status:** Accepted. Gareth Hughes, 2026-12-07: after testing the Agents and skills screen (skill files, a new skill and
importing a skill folder were missing) and hearing they were slice 8's, "might as well do it now then"; on this record,
"Accept".
**Amends:** the slice 8 row of [proposal 0001 §16](../proposals/0001-architecture-plan.md#16-build-order) and
[0048](0048-slice-3-in-four-parts.md) (slice 3 gains a fifth part).
**Privacy:** screening all No for the build order. Import from a Git address fetches from the network the address the
user types; its feature document screens that.

## Context

3d built the Agents frame and opened a skill's `SKILL.md` in the agent editor, but its side panel drew "New agent or
skill" and an import item the build could only half honour. The skills manager (`Skills.dc.html`: a skill's files,
"Agents that carry it", import from a folder, a file or a Git address, export, where it came from, Safety) was slice 8.

## Decision

The skills manager is built now, as slice 3e, before slice 4, in two steps:

1. **Skill files** ([feature 0011](../features/0011-slice-3e-skill-files.md)): a skill's files with their subfolders,
   each edited and saved inside that skill only; Add a file; New agent or skill offers both; import a folder with a
   `SKILL.md` in it. Built 2026-12-07; infosec passed with comments, fixed.
2. **The rest of the Skills frame**: import from a `.zip` or `.skill` file and from a Git address, export, Duplicate,
   "Agents that carry it", "Where this one came from" with Import again to update, and Safety's "Ask before running its
   scripts".

The agent Form view, the workflow diagram and the Run view stay in slice 8.

## Consequences

- Slice 4, the pay-back point, starts later by the size of 3e.
- Import from a Git address is Saffron's first fetch on the user's behalf outside a provider; it follows ADR 0028's
  rules for running git on untrusted content and gets its own infosec review.
