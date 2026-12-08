# 0054 — Fixing slice 3's code review: the Minors and nits

**Date:** 2026-12-07
**Status:** Accepted on record (ADR 0042). None of these is a security exception or data leaving the machine. Two
rules change user-visible behaviour; they carry out what feature 0007 already said and are listed for the owner below.
**Decided by:** Claude, on record (ADR 0042), pending review.
**Amends:** feature 0007 (3a: skills need Read, an unknown model, starting from the chosen root), feature 0008 (3b:
lone surrogates, error 206, the first miss with no session), feature 0009 (3c: one preview store, `ImportPartial`,
AC-4's titled links, the kept-aside skill copy), feature 0010 (3d: refusals in a dialog, re-reading a clean file,
Discard and the held move, semantic properties), features 0011 and 0012 (3e: unopenable rows, Safety's unknown code,
Duplicate, the Git address's dot segments), ADR 0049 (the Changes round, a patch's sections, rename memory), PIA
[0002](../privacy/0002-skill-import-from-git.md) (the clone folder goes when the preview does).
**Amended by:** [0057](0057-applying-the-2026-12-08-design-answers.md) (the placeholder sentences DQ-128 to DQ-144
are answered; DQ-128's Reload asks first when there are unsaved changes).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) and [0002](../privacy/0002-skill-import-from-git.md). No
new data class; nothing new leaves the machine.
**Risks:** R-062 raised (Open, owner Gareth Hughes). On Windows a 64 KiB declared-output schema can exceed
`CreateProcess`'s 32,767-character command line. Error 206 maps to `arguments_too_long`; the cap is not lowered;
Windows CI is off.
**Proposal:** none. The findings are in [review 0001](../reviews/0001-slice-3-code-review.md), which marks each.

## Context

[0053](0053-fixing-slice-3s-code-review-the-majors.md) fixed review 0001's Majors. This record holds the choices made
fixing its Minors and nits, so the feature briefs and ADR 0049 stay true. Most fixes had one obvious form; the ones
below had two.

## Options considered

Each decision below names the option not taken, in brackets.

## Decision

1. **3a m-1, skills need Read.** An agent with skills must list `Read` in `tools`, or it does not load; the problem is
   on its `skills` line. One shared rule, `AgentParser.CheckSkillsReadable`. The skills manager's Add offers only such
   agents. The importer writes an agent with no `Read` without the shared engineering-rules skill, says so in the
   preview, and never adds `Read`. (Not taken: inlining `SKILL.md` bodies, which leaves the skill's other files
   unreachable, against AC-5; adding `Read` on import, which widens a `disallowedTools: Read`.)
2. **3a, an unknown model** (feature 0007 §1.2, infosec L-1 of 3a). A `model:` the provider does not list is a load
   error on its line. The list is read once per listing or load; if it cannot be read, each `model:` line is a
   problem and agents without one load. (Not taken: rewording §1.2 to drop the check.)
3. **3a m-2, the chosen root.** The agent chip and Try in a thread start the agent from the folder it was chosen in,
   through a new start overload carrying the origin. (Not taken: replacing the name-only overload, which the harness's
   `--agent` uses.)
4. **3b m1, lone surrogates.** A lone surrogate in returned JSON is a per-field ask-again reason ("{field} is not
   valid text."), or "The reply is not valid text." for a bad field name. (Not taken: one catch for the whole reply.)
5. **3b m3, error 206.** Win32 error 206 maps to the existing `arguments_too_long`. The cap stays; the gap is R-062
   and [docs/ci.md](../ci.md). (Not taken: lowering the cap, or a new code.)
6. **3b n6, a first miss with no session** fails with `output_invalid_not_asked_again`, so the card does not say
   "asked twice". (Not taken: reading the attempt number from the store.)
7. **3c m-1 and 3e step 2 m-1, one preview store.** One store serves every import source. The dialog lets the preview,
   and its package or clone folder, go at once on any answer but Import; the 10-minute expiry stays. (Not taken:
   relying on the expiry alone.)
8. **3c m-2, a partial import.** A new `ImportPartial` result names what was written, and the list refreshes. (Not
   taken: `ImportFailed` with a new reason.)
9. **3c n-2, AC-4.** The code now counts every relative link, titled links too. (Not taken: narrowing AC-4.)
10. **3c n-5 and its follow-up, an old skill copy.** A copy moved aside is put back on any failure. If it cannot be,
    it is kept as `skills/.kept-<id>`, never swept and never listed; event 1112 logs the HResult only, and the first
    failure is thrown. (Not taken: making the sweep skip such folders.)
11. **Design answers m-1 and its follow-up, the Changes round.** The round counts turns from the snapshot rows. A
    start opens a turn, an after-turn row closes it, and a start while one is open counts the open one; a running
    turn is left out. (Not taken: counting steps, as an ask-again turn has two; reading the event log.)
12. **Design answers m-2 and its follow-up, a patch's sections.** A patch keeps its own file's sections, and its first
    section must name the entry's path in git's quoted or plain form; otherwise it cannot be read. (Not taken:
    refusing every patch with more sections.)
13. **Design answers n-1, renames.** A pair once listed with renames is never listed without them; a later timeout
    fails the list. (Not taken: switching to no renames, as file ids could move.)
14. **3d m2 and its follow-up.** New agent, New skill and Duplicate say a refusal in a dialog, not on the open file's
    line. (Not taken: a new status line under the New rows, a layout change.)
15. **3d m3.** A clean open file is read again on refresh, and applied only if its version changed and nothing was
    typed or saved meanwhile. (Not taken: re-reading every time.)
16. **3d m5 and its follow-up.** Discard, in the toolbar or the leave dialog, lets a held Workspace move go. New,
    Import, From a file and From a Git address act on the Workspace's place unless unsaved changes hold the move.
17. **3d m6.** Rows and the View switch announce their state through semantic properties (", selected", "Unsaved
    changes", pressed).
18. **3e step 1.** m1, m2: names Saffron never opens and unreadable subfolders are listed as rows that cannot be
    opened, and an agent whose skill has an unreadable folder stays a Problem. m5: small touchpad wheel deltas are
    carried per text view. n6: a tooltip watches its control's ancestors while it shows.
19. **3e step 2.** m-3: Safety says the code is unknown when a skill's files could not all be read
    (`SkillFolder.ScriptsUnknown`). m-4: Duplicate is an async command and runs once. n-1: dot segments in a Git
    address are checked on the path as typed. (Not taken: returning the normalised `AbsoluteUri`, which changes what
    the user typed.)
20. **Raised to the designer, not changed.** 3d m4, Reload discarding unsaved edits without asking, is DQ-128 (it
    touches DQ-88). New sentences are placeholders DQ-129 to DQ-144, in the last section of the
    [build plan](../design/DELTA-2026-12-07-build-plan.md).

## Rationale

As in 0053, a fix that could fail open or closed fails closed: an agent whose skills it cannot read, or whose model
the provider does not list, does not load, and the importer narrows rather than widens. Where the code and an
acceptance criterion disagreed, the code moved (AC-4, §1.2). New wording is a placeholder with a designer question,
which keeps this round inside ADR 0042's on-record scope.

## Consequences

- **Positive:** every Minor and nit in review 0001 is fixed, raised to the designer or deferred below. Contracts change
  additively (`ImportPartial`, a start overload with an origin, `SkillFolder.ScriptsUnknown`).
- **Negative / trade-offs:** two rules make agents that loaded before refuse to load: skills without `Read`, and a
  model the provider does not list. Both fail closed, with the reason on the agent's line and no file changed. They
  carry out what feature 0007 already said, so they are accepted on record and listed for the owner's review as
  user-visible behaviour (ADR 0042).
- **Risks:** R-062 (above). The sentences for DQ-128 to DQ-144 may change when the designer answers.
- **Deferred, on record:** the changes listing's per-pair rename memory grows by one small key per pair for the life
  of the process (`IGitTool` has no per-thread hook, and a bound would undo decision 13). The import preview calls
  `provider.ModelsAsync` directly; it cannot throw with the Claude adapter's fixed list, and is to be handled with the
  next adapter. `DefinitionProblem` cleans its reason only at construction and does not clean `File` (infosec N-1,
  Low). A kept-aside skill copy is not named in the failure dialog. The focus rings of DQ-79 and DQ-83 and item 8's
  layout stay visual checks; DQ-91's missing scrim and DQ-93 stay fidelity checks.
- **Verdicts:** the reviewer blocked the first pass on two Majors the fixes introduced (the importer writing an agent
  that does not load, and the round counting an ask-again twice), then passed with comments. Infosec approved with
  one Medium (the importer case) and four Lows, then approved on re-check.

## Related Decisions

- [0042](0042-what-comes-to-the-owner.md): why this is on record.
- [0053](0053-fixing-slice-3s-code-review-the-majors.md): the Majors of the same review.
- [0048](0048-slice-3-in-four-parts.md), [0049](0049-applying-the-2026-12-07-design-answers.md),
  [0050](0050-the-skills-manager-comes-forward.md): the parts and answers these fixes amend.
- [0051](0051-slice-4-in-three-parts.md): slice 4, paused until this review.
