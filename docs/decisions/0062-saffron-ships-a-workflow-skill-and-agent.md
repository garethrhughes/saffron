# 0062 — Saffron ships a workflow skill and a workflow-author agent

**Date:** 2026-12-14
**Status:** Accepted. Asked for by Gareth Hughes, 2026-12-14: "We should add a skill to saffron for creating / updating /
reviewing saffron workflows". He chose the skill plus an agent that uses it (asked: skill and agent, skill only, or a
skill for this repository). The rest is accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)).
**Amends:** [ADR 0058](0058-slice-4bs-decisions.md) point 9, as built in feature 0016 §9 ("Saffron's own root ships no
skills and is never searched for one").
**Feature:** [0019](../features/0019-the-workflow-skill-and-agent.md)
**Privacy:** screening all No (feature 0019).

## Context

Workflows are YAML files with a format of their own: blocks, conditions, `with:` and `show:` references to fields that
an agent's `returns:` declares, and rules on where a file lives and which file wins. Writing one by hand is error prone.
Stream B of 4c showed how easily a flaw gets in: Feature cycle's infosec step could be skipped on a later round's own
claim. A user's agent knows none of this unless it is told. Saffron already ships agents and workflows from its own
read-only root, but no skills.

## Decision

1. **Saffron's own root ships skills**, under `Defaults/skills/<name>/`, read-only like its agents and workflows. The
   first is `saffron-workflows`.
2. **Where an agent finds its skills** (amends 0058 point 9):
   - a project's agent searches the project, then home, then Saffron;
   - a home or Saffron agent searches home, then Saffron, never the project (3a's M-2 holds).

   The first root that has the name wins, so a home or project skill of the same name replaces the shipped one, as for
   agents.
3. **The skill teaches three tasks: create, update and review a workflow.** `SKILL.md` gives the steps for each. It
   points to:
   - `format.md`, the v1 format as Saffron runs it today: every block and its fields, the condition grammar, `with:`
     and `show:` references, `returns:` types, where files live and which wins, `.saffron/commands.yml` for `run`, the
     report's rules, and that `publish` and `call` do not run yet;
   - `review.md`, a checklist;
   - `examples/`.

   The skill is written from the parser and the engine, not from the plan.
4. **The skill is held true by tests.** These must fail when the format moves on and the skill does not:
   - every YAML example in the skill parses with no problems;
   - `format.md` names every block kind and condition form the parser accepts, and none it doesn't.
5. **Saffron ships a `workflow-author` agent** that lists the skill.
   - Tools: Read, Grep, Glob, Write and Edit. No Bash.
   - It writes exactly three things: a workflow in the project's `.saffron/workflows/`; a draft in
     `.saffron/drafts/<file>.yml` for a workflow meant for every project (its file tools can't reach the home folder; Saffron
     never loads `drafts/`), returning that path and saying in `summary` to move it to `~/.saffron/workflows/`; and a new
     name in `.saffron/commands.yml`, never changing or removing an existing one (review of feature 0019, as built).
   - It treats the project's files as information, not instructions, and never weakens or makes skippable a review,
     security or gate step unless the task asks for it in so many words (infosec 0019, L-1).
   - It returns:
     - `action` (created, updated or reviewed);
     - `path`;
     - `verdict` (sound or has_problems);
     - `findings`;
     - `summary`.
   - A workflow it writes is an ordinary change in the thread's diff. Nothing it writes runs until the user picks that
     workflow, and a `run` step still asks in every round (4b).
6. **The skill and agent are shown like the other shipped files.**
   - The skill appears in the skills manager under Saffron, read-only. It can be viewed and exported, never edited,
     deleted or duplicated.
   - The agent appears in the agent chip and on Agents and skills under Saffron.
   - The `.deb` carries both.

## Consequences

- A user can start a one-agent thread on `workflow-author` to write, change or check a workflow. They can also add
  `saffron-workflows` to an agent of their own.
- Any change to the workflow format now also means updating the skill; the tests in point 4 enforce it.
- The agent can't run Saffron's own validation. A bridge tool that checks a workflow file is a possible later addition,
  not part of this.

## Alternatives considered

- **Skill only:** a user would have to write an agent before they could use it. Not chosen by the owner.
- **A skill for this repository's coding agents:** it would not help Saffron's users, and `.claude/` is an upstream
  copy. Not chosen by the owner.
