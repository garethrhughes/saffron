# 0053 — Fixing slice 3's code review: the Majors

**Date:** 2026-12-07
**Status:** Accepted on record (ADR 0042). None of these is a security exception, a change to a settled decision or
data leaving the machine.
**Decided by:** Claude, on record (ADR 0042), pending review.
**Amends:** feature 0007 (3a: an unreadable agent copy fails closed), feature 0009 (3c: the loose front-matter reader
and `disallowedTools`), feature 0010 (3d: hidden rows, the unreadable row, saves and their file, AC-10), feature 0012
(3e step 2: Import again, which agents are offered a home skill), ADR 0049 (the JSON view's escaping; the CLI's
refusals as `RuntimeTrust` values, as git's are `GitState` values).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md). No new data class; nothing new is stored, logged or sent.
**Risks:** no R- rows raised, accepted or closed.
**Proposal:** none. The findings are in [review 0001](../reviews/0001-slice-3-code-review.md), which marks each.

## Context

Slice 3's parts went through infosec only, so the owner paused slice 4 until slice 3 had a code review (2026-12-07).
Review 0001 found Majors in 3a, 3c, 3d, 3e step 2 and the design answers. Fixing them meant choosing between ways to
fix them. This record holds those choices, so the feature briefs they amend stay true. Each fix is one commit on
`main`, named below.

## Options considered

Per finding, the option not taken:

- 3a M-1: refuse the thread when it loads, or treat a missing content row as no copy. The second makes the thread
  the assistant again, with the assistant's tools.
- 3e step 2 M-1: record which skill an import produced. That needs a schema change; filtering the source again does
  not.
- 3d M3: show a "Saving…" state while a save waits. That needs new wording from the designer.

## Decision

1. **3a M-1, an unreadable agent copy fails closed** (cfb38e7). If a thread's stored agent copy cannot be read (it
   does not parse, or its content row is missing), each of its turns ends Failed with the new
   `RunErrorKind.AgentCopyUnreadable` (code `agent_copy_unreadable`), not retryable, before the provider starts.
   `GrantedFor` gives it no tools, and it keeps its agent's name. The refusal is at the turn, not when the thread
   loads. A missing content row is a flag on `ThreadCopyRecord` (`AgentFileMissing`), not an absent record, because an
   absent record would make the thread the assistant again. The sentence is a placeholder, designer question DQ-127.
2. **3c M-1, block lists and `disallowedTools`** (1cbff10). The loose front-matter reader reads `- item` block lists
   as lists. A key whose lines mix list items and text is refused. If one `disallowedTools` entry cannot be read, the
   whole agent is refused ("disallowedTools has an entry that is not a tool name."). `Bash(...)` forbids all of Bash.
   `disallowedTools` matches case-insensitively. A valid name Saffron does not have (`WebFetch`, `mcp__…`) changes
   nothing. A `tools:` entry of the wrong shape is left out, so a bad entry can only narrow the tools.
3. **3e step 2 M-1, Import again keeps to its skill** (ecfc86c). At preview and at import, Import again plans the
   whole source again, then filters the plan to the named skill (`ClaudeImportPlanner.OnlySkill`). Nothing records
   which skill an import produced, so the schema is unchanged. The preview's fingerprint is still the whole source's.
   The reported case where the name differs from the folder did not reproduce, because `CheckName` refuses it at
   import. So there is no fallback to the parent folder.
4. **3e step 2 M-2, which agents are offered a home skill** (caf125c). A project has a skill when its
   `skills/<name>` exists as a folder or a link. When it does, that project's agents are not offered the home skill
   of the same name, in the chip or in `AddSkillToAgentAsync`.
5. **3d M1, hidden rows** (b1fdf6a). `DefinitionRow` gains `Hidden` (default false), so a hidden row can be told
   apart from a load problem. Every successful save reads the list again.
6. **3d M2, an unreadable row** (e3c1cf4). A listed row that cannot be read stays selected and shows its reason in
   place of "Choose an agent or a skill.". It uses existing sentences only.
7. **3d M3, a save lands on its own file** (3e9f307). A save applies its result only to the file it was for. While
   a save waits, opening another file does nothing and Discard is off. There is no "Saving…" state, so no new
   wording. Leaving the destination is allowed; the wait for the command lease has no limit, and the save still
   lands on its file.
8. **3d M4, AC-10 is partly unverified** (8cd2362). AC-10 is marked partly unverified. A hand run at 960x640 in all
   three themes is recorded in feature 0010. Still missing: expected boxes for the Agents screen at the minimum size,
   and a `check-geometry` run against them.
9. **Design answers M-1, the `{ }` JSON view's escaping** (3940a6b). The JSON view writes with
   `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` (the text is only ever drawn in a native label), then applies
   `HiddenCharacters.Replace`. Hidden characters now draw as U+FFFD, not `\uXXXX`, which matches the rows.
10. **Design answers M-2, the CLI's refusals** (f2656b7). The CLI's refusal reasons are new `RuntimeTrust.Script` and
    `RuntimeTrust.NoVersion` values, taken from Core's `RuntimeRefusalCodes`. The adapter points at those codes, as
    it does for git's. The status is "Not safe to run", with Check again, and the sentences follow git's (DQ-125,
    DQ-126). A CLI that is a script is refused in the same cases as before.

## Rationale

Where a fix could fail open or closed, it fails closed: an unreadable agent copy gets no tools, an unreadable
`disallowedTools` entry refuses the agent, and a bad `tools:` entry only narrows. Where a fix needed new wording, it
reuses existing sentences or a placeholder with a designer question (DQ-125 to DQ-127). That keeps this round inside
ADR 0042's on-record scope. No schema change was needed, so Import again filters rather than records.

## Consequences

- **Positive:** each Major in review 0001 is fixed or, for 3d M4, marked with what is still missing. The contracts
  change additively (`RunErrorKind.AgentCopyUnreadable`, `RuntimeTrust.Script`, `RuntimeTrust.NoVersion`,
  `DefinitionRow.Hidden`).
- **Negative / trade-offs:** an unreadable thread's turns fail one by one instead of the thread being refused at
  load. A waiting save blocks opening another file, with no visible state saying why. Import again plans the whole
  source each time.
- **Risks:** the sentences for DQ-125 to DQ-127 may change when the designer answers. AC-10 stays partly unverified
  until the Agents screen has expected boxes at the minimum size.
- **Follow-ups:** the review's verdicts were reviewer PASS WITH COMMENTS and infosec APPROVED. Infosec raised one
  Medium, in 4a's workflow-loading code, which nothing can reach yet, and three Lows. All are fixed in a follow-up
  round (92a364b, bc35694, ae2771b, f8f361a, 0b62b4d, 53b8c7a), which the reviewer passed with comments and infosec
  approved on re-check; review 0001's last section lists each. A workflow thread is marked unreadable until 4a's
  runner replaces that marking (feature 0013, "What 4a must keep").

## Related Decisions

- [0042](0042-what-comes-to-the-owner.md): why this is on record.
- [0048](0048-slice-3-in-four-parts.md), [0049](0049-applying-the-2026-12-07-design-answers.md),
  [0050](0050-the-skills-manager-comes-forward.md): the parts and answers these fixes amend.
- [0051](0051-slice-4-in-three-parts.md): slice 4, paused until this review.
