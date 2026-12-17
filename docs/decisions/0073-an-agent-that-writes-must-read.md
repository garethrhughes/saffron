# 0073. An agent that can write or edit files must also be able to read them

**Status:** Accepted, by the owner (Gareth Hughes), 2026-12-17: "Load problem (Recommended)", answering the decision
"an agent with Write but no Read" left open since review 0001 (ADR 0054's list for the owner). Point 3 withdrawn by the owner,
2026-12-17: "Drop it (Recommended)".
**Amends:** feature 0007 (3a: an agent runs with exactly the tools it declares) and feature 0009 AC-2 (what an import writes
loads: an agent that writes without Read is written as it is and does not load), alongside ADR 0054 point 1 (skills need Read).

## Context

Saffron hides a tool an agent was not given by denying it in the CLI's settings. The owner's live run (2026-12-17) on
Claude Code 2.1.347, which Saffron has not tested, showed that a bare `Read` deny now also refuses `Write`: the live
scenario's `fixer` agent, declared `tools: [Write]`, could not write, returned `blocked`, and its loop stopped. Tested
versions (2.1.332 to 2.1.335) allowed it. A write-only agent was always odd: `Edit` cannot work without reading, and an
agent that writes blind cannot check what it wrote.

## Decision

1. An agent whose `tools` list `Write` or `Edit` but not `Read` does not load. Its problem is on its `tools` line and names
   the fix: add `Read`. One shared rule beside `CheckSkillsReadable`; every place that lists or starts agents uses it (the
   chip, Agents and skills, workflow loading, a workflow step naming such an agent).
2. Saffron never adds `Read` itself. The importer, given such an agent, shows the problem in its preview and writes the
   file as it is, as it does for skills without Read (ADR 0054 point 1).
3. Withdrawn by the owner, 2026-12-17 ("Drop it (Recommended)"): the CLI preflight runs without the token, so it cannot run a turn that writes. A CLI version Saffron has not tested already stops at 'Use this version anyway' (ADR 0020); with point 1, no agent has the shape that met the refusal. The gap left: after 'Use this version anyway', nothing re-checks writes on that CLI version.
4. No shipped, test-fixture or known user agent is affected; the live check's `fixer` gains `Read`.

## Consequences

- An existing user agent with Write but no Read shows a load problem until `Read` is added; the message says so.
- Whether a CLI version keeps honouring a narrower policy is not checked at preflight (point 3, withdrawn by the owner); an untested version stops at "Use this version anyway".
