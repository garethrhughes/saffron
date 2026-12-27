# 0009 — Privacy impact assessment: A small agent answers approvals

**Feature:** [0046](../features/0046-a-small-agent-answers-approvals.md) · **Proposal:** none
**Date:** 2026-12-27
**Author:** Claude, for Gareth Hughes
**Screening answers that triggered it:** 1, 4

## What changes

In a thread where the user switches it on, each command that would have asked them is sent, with their own messages in the thread, to the
provider's small model, which allows it, refuses it or passes it to them. The question and the call are built, but nothing in the app uses them yet: `unverified` until it does.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The user's messages in the thread (cut), the command, its start folder, the agent's reason | confidential (may hold personal data) | the thread | to judge the command | the provider (processor), under the user's own credential | Anthropic, `unverified` region | Saffron keeps no copy of the call: its folder and CLI state are removed when it ends, and no session is kept | TLS by the CLI; no tools; fenced as data |
| The checker's outcome and reason | confidential (derived from the above) | the provider's answer | to show who decided and why | the user; the agent is told the reason of a refusal, and so the provider | `saffron.db`, in the thread's events | until the thread is deleted, with the thread | at most 200 characters; never logged |
| What the provider's program adds to each call by itself: a billing header with the program's version, and a sentence that names the program; the path of the call's own folder, which holds the user's account name; the platform, shell and operating system version; the model's name; the tokens left; the date; an id for the device and one for the session | pii (the account name and the ids), otherwise internal | the computer and the program | the program's own context; Saffron doesn't use it | the provider (processor), under the user's own credential | Anthropic, `unverified` region | Saffron keeps no copy: the call's folders go when it ends; at the provider `unverified` | TLS by the CLI; no project path. No email address in the message or a header, and an empty account id, seen on 2.1.355 with a made-up token and a stand-in for the model; not seen with a real token |
| Whether the switch is on | internal | the user | to know whom to ask | the user | `saffron.db`, with the thread | until the thread is deleted | none needed |

The provider's program adds the account's email address to each message when it uses a login folder. Saffron gives it a token and a fresh folder, and then it adds neither the address nor the account's id (seen on 2.1.355
with a made-up account and a local stand-in for the service, 2026-12-27; other versions `unverified`).

The device id differs for each fresh folder, so it doesn't link the calls to one computer; the token does link them to the account, as in every turn. For each call the program also asks the same service for its settings and its
policy limits, with no body (2.1.355).

## Necessity and proportionality

- **Why this data:** a command can only be judged against what the user asked for.
- **What less would do:** the command alone; it couldn't tell a wanted command from an unwanted one. Agents' replies, output and file contents aren't sent.
- **Alternatives considered and rejected:** a mode that never asks (sends nothing, looks at nothing); a model on the user's machine (not part of the stack).

## Transparency

- In the UI: the switch says that commands and the user's messages go to the provider's small model; each row says who decided.
- Changelog: an entry when it is built.

## User rights

- **See it:** on the command's row. **Delete it:** with the thread. **Export it:** no export exists yet (R-013). **Correct it:** the user can turn the switch off and answer themselves.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| A wrongly allowed command with the network sends the project's files, which can hold personal data, somewhere else | Low | High | Only a command Saffron can read whole reaches it, and it gets only the sites it names; off by default (R-100) |
| A leak of this data | Low | Medium | Nothing new leaves the machine but a second copy to the provider that already has it |
| Re-identification, inference, profiling | n/a | n/a | It judges commands |

## Confidentiality checks

- Neither the command, the user's messages nor the reason reaches a log (AC-19; a test is owed).
- The call's folders and the CLI's state for it are removed when it ends, by delete and by quit (a test is owed).

## Processors and transfers

Anthropic, which already receives the thread; but a workflow's `run` command may not have gone there before. No new processor, region or transfer. Region and retention `unverified` (R-013).

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** R-100.
- **Decision:** stop
- **Conditions:** nothing reaches a user until Gareth Hughes has decided, with R-100, after infosec's review and the live run (AC-20)
- **Decided by:** pending, Gareth Hughes

## Review

**Review by:** when the feature is built, or 2027-12-27, whichever is sooner.
