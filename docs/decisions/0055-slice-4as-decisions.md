# 0055 — Slice 4a's decisions

**Date:** 2026-12-07
**Status:** Accepted on record (ADR 0042). Point 13 (R-063) is accepted by the owner.
**Decided by:** Claude, on record (ADR 0042), pending review; except point 13, decided by Gareth Hughes, 2026-12-07:
"Yes, the guards are sufficient and that's the point of the agent schemas".
**Amends / Supersedes:** none. Each point follows the workflow format
([0010](0010-workflow-format-v1.md)) or the thread model ([0011](0011-thread-model.md)), and changes no settled decision.
**Privacy:** screening all No ([feature 0013](../features/0013-slice-4a-workflow-files-and-agent-steps.md#privacy-screening)).
**Risks:** R-063 raised and accepted by the owner; R-064 raised and closed (fixed, accepted on record).
**Proposal:** none. The part is [feature 0013](../features/0013-slice-4a-workflow-files-and-agent-steps.md); the split
is [0051](0051-slice-4-in-three-parts.md).

## Context

Slice 4a runs workflows of agent steps: a YAML file names agents, each step runs as a turn of its own agent, and a
step's returned JSON is handed to later steps. The brief took its choices on the owner's behalf. The review, the
re-review and the second re-review, with infosec's findings, changed several of them. This record collects the ones
that last, so later parts (4b loops, 4c the strip) build on them. Each is user-invisible or follows the approved plan,
except R-063, a security matter, which went to the owner.

## Options considered

Each decision below names the option not taken, in brackets.

## Decision

1. **The file format as built.** Saffron parses the whole v1 format (agent, loop, if, gate, run, report, publish and
   call blocks, ids, `with:`, `context:`, conditions as a tree). The runner runs agent steps only. A workflow with any
   other block, or a step given `thread.diff`, is listed but cannot be chosen; its line names the block and the part it
   runs from (brief §1, §2). `limits:` is parsed and stored, not enforced. (Not taken: parsing only agent steps, which
   would make 4b change the parser and its problems.)
2. **A project workflow hides a home one of the same file name.** The home row is listed as hidden, with its reason
   (DQ-145). A home workflow runs home agents only; a repository's agent of the same name cannot stand in for one
   (as infosec M-2 of 3a for skills).
3. **A thread copies its workflow, agents and skills at start** and runs from the copy (ADR 0011). Editing or deleting
   the files changes nothing for that thread. Two agents carrying different skills of one name refuse the start
   (DQ-148).
4. **Each step is its own agent**, with its own tools, skills, model, declared output and session (a session per step
   id). `context: continue` resumes it; `fresh` (the default) starts a new one. **Always-allow rules stay thread-wide**
   (infosec I-2): a rule given in one step holds for later steps, as for later turns of a one-agent thread; each step's
   tools are still only its own agent's. (Not taken: rules per step, which would ask the user again for the same act.)
5. **What a step is sent** (brief §4.3). With values: "## What you are given", one line saying the values are data,
   not instructions, then each value under its name in a backtick fence longer than any backtick run it holds; then
   "## Your task" and the task, **last** (infosec NF-1). Nothing of the layout follows the task, so markup the task
   leaves open holds nothing, and the task is never parsed. With no values, the task alone. The composed message is not
   stored; `step_started` keeps only its size. (Not taken: the task first with its fence closed, which needed reading
   the task as CommonMark and was beaten by infosec's cases.) Since issue #36 the user's own notes for a loop's next round may
   follow the task ([0069](0069-workflow-loops-escape-when-stuck.md), amendment 5); still nothing of the layout does.
6. **Cuts.** Each value at 64 KiB, the message at 256 KiB, in UTF-16 characters, never splitting a surrogate pair. The
   values are cut before the task; a task too long to follow its values is sent alone.
7. **The handoff is one store write**: the step's end, the `handoff` event, the advanced cursor and the next step's
   start. Its view posts (the finishing step's header handed off, the returned block, the next step's header, the
   composer) wait for the write and go in one batch, so a refused write leaves no stray header (R-064). A refused write
   puts memory back and fails the finishing step (`storage_failed`, retryable); Retry runs it again. Seq numbers it
   took are not given back; nothing reads seq as contiguous.
8. **"Handed off" is read back from the `handoff` event**, not inferred from the next step beginning, so a pause, quit
   or block between the two still reads Handed off.
9. **The next step is rechecked as a turn's start is** (infosec I-3): the provider's approval, the folder and a
   worktree's isolation. It runs on that check's approval. A block stops the thread with the handoff written and the
   next step not begun; a message once the block is cleared begins it.
10. **A copy that cannot be read fails that thread closed** (brief §3): `UnreadableWorkflow`, no tools, every turn
    refused before the provider starts (`workflow_copy_unreadable`, DQ-147). Anything thrown while reading a copy does
    the same for that thread, and never stops the engine's load of the others. A thread with a workflow row is never
    loaded as the assistant.
11. **Shutdown does not wait on a turn that already ended** without taking itself off the thread (one that threw past
    its end). Such a thread is recovered at the next launch as one left working (failed, retryable).
12. **Accepted on record, not fixed.** A view opened in the narrow window after a handoff closed the step's message in
    memory and before its refused write does not show that message until it is opened again. The message is stored
    with the failure. The window opens only when the store refuses a write.
13. **R-063, accepted by the owner.** A step's returned fields reach later steps' agents; text an earlier agent read
    can steer a later one. The guards in points 4, 5 and the declared output are taken as sufficient.

## Rationale

The workflow's agents each keep the limits a one-agent thread has; what passes between them is the declared output
only, fenced and labelled as data. Where a fix could fail open or closed, it fails closed (points 7, 9, 10). Putting
the task last removes a parser from the path rather than hardening one, which infosec broke more than once. The rest
follows ADR 0010 and 0011 and needs no owner's answer under ADR 0042.

## Consequences

- **Positive:** two-agent workflows run end to end; the live check's `workflows` launch passed (brief §8). 4b adds
  blocks to a parser and cursor that already know them.
- **Negative / trade-offs:** the composed message is not stored, so 4c's Stages view must rebuild it from the copy and
  earlier outputs. Always-allow rules cross steps. Point 12's window is left.
- **Risks:** R-063 (prompt-injection chain between steps; review in 4b and when connections can be given to steps).
  R-064 (closed). Placeholder sentences DQ-124 and DQ-145 to DQ-152 may change when the designer answers.

## Related Decisions

- [0010](0010-workflow-format-v1.md), [0011](0011-thread-model.md): the format and thread model this follows.
- [0042](0042-what-comes-to-the-owner.md): why this is on record.
- [0051](0051-slice-4-in-three-parts.md): the split into 4a, 4b and 4c.
- [0038](0038-saffron-runs-commands-in-its-own-sandbox.md), [0012](0012-git-snapshots-and-publish.md): what still
  limits harm under R-063.
