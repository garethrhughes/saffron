# 0048 — Slice 3 is built in four parts

**Date:** 2026-12-06
**Status:** Accepted. Gareth Hughes, 2026-12-06: "Lets proceed with 3a today", on the four-part split below.
**Amends:** the slice 3 row of [proposal 0001 §16](../proposals/0001-architecture-plan.md#16-build-order).
**Privacy:** screening all No (build order only; each part screens its own feature document)

## Context

Slice 3 adds agent and skill files under `.saffron/`, the agent's declared output and its check, the Markdown view of
the agent editor, and import from a folder through the Claude-format adapter. Each is a reviewable change on its own,
and only some of them are needed for the slice's exit ("the imported `developer` agent runs in a thread and returns
valid JSON") or for slice 4, whose workflow conditions read only the declared JSON.

## Decision

Slice 3 is built as four parts, in this order, each ending in something that runs.

| Part | Scope | Runs at the end |
|---|---|---|
| **3a Agent and skill files** | The definition store over `.saffron/` and `~/.saffron/`; the agent file (front matter, instructions, a declared `returns:` block that is parsed and checked but not yet asked for) and skill folders; load errors; choosing an agent for a new thread; the thread's copy of its agent and skills (ADR 0011, G17); instructions and skills reaching the provider; an agent's tool list narrowing what the thread is offered | An agent file written by hand runs in a thread with its instructions, skills, model and tools ([feature 0007](../features/0007-slice-3a-agent-and-skill-files.md)) |
| **3b Declared output** | The output schema through the provider interface; the reply checked at the end of a run, one retry, then the step fails; `step_finished` with the returned JSON; the fields shown in the thread | An agent returns valid JSON; an invalid reply is retried once, then the thread fails |
| **3c Import** | Import from a folder with the Claude-format adapter: agents, skills, the shared rules as one skill, the role table's interfaces, conflicting lines flagged; origin and content hash stored | **Slice 3's exit:** the imported `developer` agent runs and returns valid JSON |
| **3d Agents screen** | The Agents and skills destination with the Markdown view of the editor (`Agents.dc.html`), save, "Try in a thread"; checked against the reference renders | An agent is edited in the app and run |

3d is not on the path to slice 4 and may run beside it.

## Consequences

- 3b, the riskiest part (how the CLI holds to a schema), is reached early; if it is weak, the change stays in the
  adapter, before slice 4 depends on it.
- Until 3d, agents are written by hand or imported (3c); there is no editor in the app.
