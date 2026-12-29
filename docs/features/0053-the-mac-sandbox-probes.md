# 0053 — The Mac sandbox probes

**Date:** 2026-12-30
**Status:** Built, 2026-12-30: 51 of 51 probes. Infosec APPROVED WITH EXCEPTION (the owner's answers); its three points are done. The code review's second round was BLOCK on three points, since fixed with the rules it had tried; it has not looked again. [ADR 0090](../decisions/0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md) accepted by the owner, 2026-12-30.
**Source:** Manual (Gareth Hughes, 2026-12-30)
**Related proposal:** [0005](../proposals/0005-saffron-on-the-mac.md), part 2

## Summary

Every guarantee of the Linux sandbox is checked on a Mac by a script that can be run again, and the decision record says which are the same, done another way, or weaker.

## Background / Motivation

Proposal 0005 rests on checks made by hand, and spike S10's Mac script had a network rule that let commands reach the internet. The parts
that build the sandbox need answers that can be repeated on each new macOS.

## Scope

**In scope:** the probes, in `spikes/s10-command-sandbox/macos/`, in place of `probe.sh`; ADR 0090; the risks.

**Out of scope:** any change to the app. The probes become C# tests in part 4, when there is a Mac `ICommandSandbox` to run them through.

## Acceptance Criteria

- **AC-1** Given a Mac, when `probes.py` is run, then each row of ADR 0090's table has a probe, and the results are written beside part A's.
- **AC-2** Given a probe that says something is refused, when it passes, then a control shows the same action succeeding without the rule, or the
  error is the sandbox's own. If a plain command can't run, the script stops.
- **AC-3** Given a weakness, when its probe runs, then it is marked GAP and passes only while the weakness is as described.
- **AC-4** Given the script, when it runs, then it reads no secret of the user's, ends no process it didn't start, and leaves nothing behind, also when
  interrupted, but for one harmless line in launchd's list that no command removes.
- **AC-5** Given the open rows of the proposal (reflogs, nested repositories, names in home), then each has an answer with a probe.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Not this part. The design it records lets a command on a Mac read other programs' environments and arguments, and what a command prints is stored and sent (M-7) |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | As above: the agent and its provider, once commands run |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Output follows the thread's record |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The probes' only internet call is one empty connection to 1.1.1.1, as spike S10's did |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md), addition of 2026-12-30.

## Open Questions

None. M-1, put again, and M-6 to M-10 were answered by the owner on 2026-12-30 (ADR 0090).
