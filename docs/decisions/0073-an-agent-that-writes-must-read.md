# 0073. An agent that can write or edit files must also be able to read them

**Status:** Accepted, by the owner (Gareth Hughes), 2026-12-17: "Load problem (Recommended)", answering the decision
"an agent with Write but no Read" left open since review 0001 (ADR 0054's list for the owner).
**Amends:** feature 0007 (3a: an agent runs with exactly the tools it declares), alongside ADR 0054 point 1 (skills need Read).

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
3. The CLI preflight's canary checks that an agent given `Read` and `Write` (and denied the rest) can write a file, so a CLI
   version that refuses writes under Saffron's policy is caught before it runs a thread.
4. No shipped, test-fixture or known user agent is affected; the live check's `fixer` gains `Read`.

## Consequences

- An existing user agent with Write but no Read shows a load problem until `Read` is added; the message says so.
- Whether a CLI version keeps honouring a narrower policy is now checked at preflight rather than found mid-thread.
