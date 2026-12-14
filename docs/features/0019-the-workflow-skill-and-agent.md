# 0019 — The workflow skill and the workflow-author agent

**Date:** 2026-12-14
**Status:** Built (2026-12-14), through `create-feature`; review and infosec to follow.
**Source:** Manual: Gareth Hughes, 2026-12-14: "We should add a skill to saffron for creating / updating / reviewing
saffron workflows". He chose a skill plus an agent. The decisions are in [ADR 0062](../decisions/0062-saffron-ships-a-workflow-skill-and-agent.md).
**Builds on:**
- [feature 0011](0011-slice-3e-skill-files.md) and [feature 0012](0012-slice-3e-skills-manager.md): skill files and the
  skills manager.
- [feature 0016](0016-slice-4b-the-other-blocks.md) §9: Saffron's own root.
- [feature 0018](0018-slice-4c-strip-stages-feature-cycle.md): Feature cycle, and the field check on shipped workflows.

## Summary

Saffron ships a skill, `saffron-workflows`, that teaches an agent to create, update and review a Saffron workflow. It
also ships an agent, `workflow-author`, that uses the skill. Saffron's own read-only root starts carrying skills. A
project's or home agent can find a shipped skill after its own roots.

## Scope

**In scope:**
- skills in Saffron's own root;
- the skill-root order of ADR 0062 point 2;
- the skill's files;
- the tests that hold it to the parser;
- the agent;
- the skills manager and agent chip showing both read-only;
- the `.deb`.

**Out of scope:**
- a bridge tool that validates a workflow;
- any change to the workflow format;
- new design. The shipped skill is shown the way shipped agents already are.

## Acceptance Criteria

- **AC-1:** `Defaults/skills/saffron-workflows/` holds:
  - `SKILL.md`, with a `name:` and a `description:`;
  - `format.md`;
  - `review.md`;
  - `examples/`, with at least a one-agent workflow, a review loop, an `if`/else with a gate, and a `run` step with
    its `commands.yml` entry.

  It loads with no problems.
- **AC-2:** A project agent that lists `saffron-workflows` gets the shipped skill when neither the project nor home has
  one of that name. With a project or home skill of that name, it gets that one instead. A home or Saffron agent never
  gets a project's skill.
- **AC-3:** `SKILL.md` gives the steps for each of the three tasks:
  - **create:** what the workflow is for, its steps, which agent returns what, where the file goes;
  - **update:** read the file and its agents first, and keep every reference valid;
  - **review:** go through `review.md` and report findings.
- **AC-4:** `format.md` describes the format as the parser accepts it:
  - every block kind and its fields;
  - the condition forms;
  - `with:` and `show:` references, including `thread.diff`;
  - the `returns:` types;
  - roots and precedence;
  - `commands.yml`;
  - the report's `save_to` rules;
  - the thread's copy;
  - that `publish` and `call` are parsed but do not run yet.
- **AC-5:** `review.md` checks at least these:
  - every `<step>.<field>` read is returned by that step;
  - every loop has a round limit;
  - a security or review step can't be skipped on a later step's own claim (the stream B lesson);
  - a gate comes before anything the user must approve;
  - `run` steps name commands that exist in `commands.yml`;
  - no secrets are written into `with:`;
  - names are unique;
  - the agents exist where the workflow's root can find them.
- **AC-6:** Drift tests:
  - every YAML block in the skill's Markdown, and every file in `examples/`, parses as a workflow (or as `commands.yml`
    where it is one) with no problems;
  - `format.md` names every block kind and condition form the parser knows, and no others.
- **AC-7:** `Defaults/agents/workflow-author.md` exists:
  - tools: Read, Grep, Glob, Write and Edit; no Bash;
  - skills: `saffron-workflows`;
  - returns: `action` (one_of created, updated, reviewed), `path` (path), `verdict` (one_of sound, has_problems),
    `findings` (objects with `severity`, `where` and `what`) and `summary` (text that shows);
  - it is basic, like the other shipped agents, and has no vendor names.
- **AC-8:** The skills manager lists the shipped skill under Saffron as read-only, with View and Export only. The agent
  chip and Agents and skills list `workflow-author` under Saffron. A home file of either name hides the shipped one.
- **AC-9:** The `.deb` installs `defaults/skills/saffron-workflows/**`.
- **AC-10:** Nothing new is logged. As always, a skill's text is never logged.

## 1. The engine

`DefinitionStore.SkillRootsFor` follows ADR 0062 point 2, and its comment changes with it. Listing skills includes
the Saffron root, marked read-only, as listing agents and workflows already does. The run folder's `skills/` copy is
unchanged: a shipped skill is copied like any other.

## 2. The skill

Write it from the parser (`src/Saffron.Yaml`, `src/Saffron.Core/Workflows`) and the engine. Do not write it from the
plan. Keep it plain and short, and give one example per idea. No vendor names. A reader with no knowledge of Saffron
should be able to write a valid workflow from it.

## 3. The agent

The agent should:
- read `AGENTS.md` or `README.md` first;
- write only under the project's `.saffron/workflows/`;
- for a workflow meant for every project, write a draft to `.saffron/drafts/<file>.yml` (never loaded) and say to move it
  to `~/.saffron/workflows/`;
- never write `commands.yml` without saying so in `summary`.

## 4. UI

There is no new drawing. The skills manager's Saffron rows follow the shipped agents' read-only state. If the manager
has no read-only state for skills yet, add it with the shipped agents' look. A design question is needed only if
that look can't be reused.

## 5. Tests

| AC | Tests |
|---|---|
| AC-1, AC-6 | `SaffronSkillTests` (Core): loads, examples parse, the vocabulary matches the parser |
| AC-2 | `DefinitionStore` skill-root tests: project, home, Saffron, and that a project skill never reaches a home agent |
| AC-7 | `SaffronRootTests`: the agent loads with its skill and returns |
| AC-8 | Skills manager view-model tests; the hide-by-home test extended |
| AC-9 | The `.deb` targets test, or its listing |

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It ships text files; nothing about a person is touched |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | An agent the user starts reads the shipped skill, which holds no user data |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing new is stored |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The agent runs through the existing provider, like any agent |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** No PIA: Saffron ships a skill and an agent as read-only files, and nothing about a person is stored or leaves the machine. Data inventory: no change.

## Risks

- **The skill drifts from the format.** The AC-6 tests hold it.
- **A written workflow is unsafe.** It is a change in the diff like any other. It runs only when the user picks it,
  and its `run` steps still ask.

## Open Questions

None. Everything is decided in ADR 0062.
