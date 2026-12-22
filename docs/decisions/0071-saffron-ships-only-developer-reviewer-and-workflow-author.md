# 0071. Saffron ships only the developer, the reviewer and the workflow author

**Status:** Accepted, by the owner (Gareth Hughes), 2026-12-15: "Drop the included agents back to just developer,
reviewier, workflow-author and the saffron-workflows skills, drop the rest". Amends
[0061](0061-slice-4cs-decisions.md) point 6. Amended by
[0082](0082-the-assistant-knows-saffrons-own-files.md): a second skill, `saffron-files`.

## Context

Since slice 4c (ADR 0061 point 6, 2026-12-14) Saffron's own read-only root has shipped a "Feature cycle" workflow and
four basic agents for it: `feature-intake`, `architect`, `infosec` and `decision-log`. It already shipped `developer`,
`reviewer` and "Build with review" (ADR 0058), and since feature 0019 `workflow-author` and the `saffron-workflows` skill
(ADR 0062).

The owner keeps a fuller Feature cycle and its agents in their own `~/.saffron`, which take the place of the shipped ones
by name. The shipped copies are a second, thinner version of the same thing to keep in step.

## Decision

1. **Saffron's own root ships** the agents `developer`, `reviewer` and `workflow-author`, the skill `saffron-workflows`,
   and the workflow "Build with review", which uses only the developer and reviewer.
2. **It no longer ships** "Feature cycle" (`feature-cycle.yml`) or the agents `feature-intake`, `architect`, `infosec`
   and `decision-log`. A user who wants them writes them in `~/.saffron` or a project's `.saffron`.
3. **Nothing else about Feature cycle changes.** The engine features built for it stay: the Stages view, its headline,
   gates, the loop escapes and the report. They are tested with workflows the tests define, not the shipped file.
4. **Slice 4's live exit (S4c-1)** runs a Feature cycle the scenario writes into its scratch project's `.saffron`, not a
   shipped one.

## Consequences

- **Positive:** one Feature cycle to keep up to date, the owner's. The shipped root holds only what a new user needs to
  start: one agent, a review loop and help writing workflows.
- **Negative:** a new user gets no security-review step out of the box. The `workflow-author` agent and the
  `saffron-workflows` skill can write one for them.
- Threads already started keep their own copies of their workflow and agents (ADR 0011), so they are not affected.
