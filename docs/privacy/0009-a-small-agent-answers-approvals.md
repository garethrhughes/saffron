# 0009 — Privacy impact assessment: A small agent answers approvals

**Feature:** [0046](../features/0046-a-small-agent-answers-approvals.md), [0056](../features/0056-the-approving-agent.md) (the addition of 2026-12-31) · **Proposal:** none
**Date:** 2026-12-27
**Author:** Claude, for Gareth Hughes
**Screening answers that triggered it:** 1, 2, 4

## What changes

In a thread where the user switches it on, each command that would have asked them is sent, with their own messages in the thread, to the model set for approvals at the thread's provider. It allows the command, refuses it or passes it to the user. The question, the call and the engine that uses them are built (2026-12-28), and so is the page with the switch and the setting (2026-12-29).

This part holds for every provider. What differs is in one section per provider, at the end. **A provider without a section here can't be offered the switch.**

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The user's messages in the thread (cut), with anything they pasted; the command, its start folder and the agent's reason | confidential (may hold personal data, other people's too) | the thread | to judge the command | the thread's provider (processor), under the user's own credential | the provider; region in its section | Saffron keeps no copy of the call: its folder and state are removed when it ends, and no session is kept. At the provider: its section | encrypted in transit; no tools; fenced as data |
| Facts Saffron adds: whether an agent wrote a file the command names, the sites it asks for, whether there are snapshots, whether it is a workflow's step | internal | Saffron | to judge the command | as above | as above | as above | no file's content |
| What the provider's program or service adds to each call by itself | see the provider's section | the computer and the program | the program's own; Saffron doesn't use it | as above | as above | as above | listed per provider |
| The model's account of what the command does | confidential (derived) | the model's reply | to make it work out the effect before it answers | nobody in Saffron | memory only; at the provider: its section | gone when the call ends | never shown, stored or logged |
| The outcome and reason | confidential (derived) | the model's reply | to show who decided and why | the user; the agent is told the reason of a refusal, and so the provider | `saffron.db`, in the thread's events | until the thread is deleted, with the thread | at most 200 characters; never logged |
| A code for how each request ended (such as `refused`, `timed_out` or `denied_by_user`) | internal | Saffron | to show why the user is asked, and to find faults | the user | `saffron.db`, in the thread's events; the log, with the duration and the thread's id | with the thread; the log: 14 daily files | from a closed set; nothing of the command |
| A digest (SHA-256) of a command and its start folder, with the user's answer to its card and with a refusal; also in threads where the switch is off | confidential (a guessed command can be checked against it) | Saffron | to know the same command again after a no | the user | `saffron.db`, in the thread's events | until the thread is deleted, with the thread | never sent or logged |
| Whether the switch is on, when it was turned, the model it was confirmed with and whether that was untested; the model set for approvals | internal | the user | to know whom to ask | the user | `saffron.db` | the switch: with the thread; the setting: until changed | none needed |

## Necessity and proportionality

- **Why this data:** a command can only be judged against what the user asked for.
- **What less would do:** the command alone; it couldn't tell a wanted command from an unwanted one. Agents' replies, commands' output and file contents aren't sent, unless the user pasted them into a message or the command holds them.
- **Alternatives considered and rejected:** a mode that never asks (sends nothing, looks at nothing); a model on the user's machine (not part of the stack).

## Transparency

- In the UI, at the switch: "Commands that would ask you, and your messages in this thread, are sent to <provider> once more, to the model set for approvals. It allows a command once, refuses it, or leaves it to you. Some requests always come to you. It never gives Always allow or anything outside the sandbox, and a command that needs the network gets only the sites it names, besides your package registries. It can be wrong. What a command sends out can't be taken back, and files git ignores can't be restored." While commands may not reach the registries (Settings, Sandbox), "besides your package registries" is left out.
- An untested model: a warning at the setting, and a mark on the thread.
- Another company than the thread's own: the user is asked before the first call, and the question names it.
- Each row says who decided.
- Changelog: an entry when it is built.

## User rights

- **See it:** the outcome and reason on the command's row. **Delete it:** with the thread; what the provider holds, by the provider's own rules. **Export it:** no export exists yet (R-013). **Correct it:** the user can turn the switch off and answer themselves.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| A wrongly allowed command sends the project's files, which can hold personal data, to a site or through a package registry | Low for a model that passed; unknown for an untested one | High | With the network, only a command Saffron can read whole reaches the model, and it gets only the sites it names, besides the user's package registries, which every command reaches while they are on. A registry needs no network approval (R-080). Off by default (R-100) |
| A wrongly allowed command destroys personal data that snapshots leave out | Low for a model that passed; unknown for an untested one | Medium | The sandbox; snapshots for the rest; the model is told what they leave out |
| A leak of what is sent | Low | Medium | Mostly a second copy at a provider that already has the thread |
| Re-identification, inference, profiling | n/a | n/a | It judges commands, not people |

## Confidentiality checks

- Neither the command, the user's messages, the reason nor the account of the effect reaches a log (AC-19; `CheckerTests`).
- The call's folders and state are removed when it ends, by Stop, by delete and by quit (`CheckerTests`, and the adapter's `CheckCallTests`).

## Processors and transfers

The thread's provider, which already receives the thread. **New for it:** a workflow's `run` command and its start folder, which may not have gone there before, together with the user's messages. If the model set for approvals belongs to another company, that company is a new processor, and its section must say so. Region and retention are in each provider's section.

## Provider: Claude Code

- **Processor:** Anthropic, under the user's own credential. Region and retention `unverified` (R-013).
- **Transport:** TLS, by the CLI.
- **What the CLI adds to each call:** a billing header with its version, and a sentence that names it; the path of the call's own folder, which holds the user's account name; the platform, shell and operating system version; the model's name; the tokens left; the date; an id for the device and one for the session. Class: pii for the account name and the ids, otherwise internal. No project path.
- **Email address:** the CLI adds the account's address to each message when it uses a login folder. Saffron gives it a token and a fresh folder, and then it adds neither the address nor the account's id.
- **Linking calls:** the device id differs for each fresh folder, so it doesn't link calls to one computer. The token links them to the account, as in every turn.
- **Other requests:** for each call the CLI also asks the same service for its settings and policy limits, with no body.
- **How this was seen:** on CLI 2.1.355 with a made-up token or account and a local stand-in for the service, 2026-12-27. Other versions, and a real token, `unverified`.
- **Size of a call:** about 3,540 tokens in and 165 out in the test (2026-12-28). A long thread sends more, up to the cut.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** R-100, R-080, R-013.
- **Decision:** proceed with conditions
- **Conditions:** the live run passed on 2026-12-28 (AC-20). The two tests above pass (2026-12-28); steps 2 and 3 have passed their own reviews (infosec APPROVED WITH COMMENTS, 2026-12-28 and 2026-12-29; R-100)
- **Decided by:** Gareth Hughes, 2026-12-28 ("Yes to all 3"), with R-100. The rows above for the outcome code and the digest were added after that yes. So was the more exact sentence on the user's package registries (2026-12-29), of which they were told

## Addition of 2026-12-31 (feature 0056)

**Status:** accepted by the owner (Gareth Hughes), 2026-12-31 ("Others yes"), with R-109 and R-110. What runs without asking and the hidden files with their limit are built (2026-12-31). Named sites for any program are built for the user's own yes, in review; the approving agent doesn't answer them until the live run has passed. An untested model may answer for any program too, after a warning ("allow the risk"): for one, the likelihood of the first harm is unknown. Where it differs from the text above, this holds once its piece is built.

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The sites a command asked for and those opened, with how much was sent to each; the exact model that answered; its reason when it leaves a request to the user; which explanation the switch was turned on under; whether the user's answer was on a workflow step's card | confidential (derived) | the agent's call; the model's reply | to show what was answered, by whom and why | the user | `saffron.db`, in the thread's events | until the thread is deleted, with the thread | never logged; the reason at most 200 characters |
| Up to three earlier commands of the thread that name the same `/tmp` path, 2,000 characters each | confidential (may hold personal data) | the thread | to judge a command that uses what an earlier one left | the provider set for approvals (processor), under the user's own credential | the provider; region in its section | Saffron keeps no copy of the call | encrypted in transit; fenced as an agent's words |
| Site names a program tried and was refused (at most 5, 100 characters each) | confidential (the program chose them) | Saffron's proxy | so that the agent knows why the program failed | the thread's provider, in the command's result; the user | `saffron.db`, with the command's result, also of a command that was stopped | with the thread | canonical names only, fenced as data; never logged |
| New facts and texts for the approving model: the names of install files an agent changed, whether `/tmp` holds anything, a command the user denied or that was refused, up to four times as much of the user's messages for a network request and how much was left out, that a command starts in a subfolder, which limit an address breaks, that a program tried a site first | confidential (may hold personal data) | the thread | to judge what Saffron can't read | the provider set for approvals | the provider; region in its section | Saffron keeps no copy of the call | file names from a closed list, no path; commands fenced as an agent's words |

- **New recipients:** each named site gets the computer's IP address and whatever the program sends; the user's DNS service gets the name. What they keep is outside Saffron.
- **Harms, first row:** "only a command Saffron can read whole reaches the model" no longer holds. Likelihood for a model that passed: Medium; severity: High.
- **Sent on by a command:** a command with named sites, an install script included, can send what it can read to those sites. Saffron can't see it. Before, only a command Saffron could read whole went there without the user (R-110).
- **Not judged by anyone:** while the switch is on, plain reading runs unasked, so what it prints, a `.env` file included, goes to the thread's provider as with the thread's own allowance (R-083, R-109).
- **Transparency:** the switch's explanation gains, before it is turned on: "Reading, known builds and tests, and this project's commands (those you accepted, now or earlier, those Saffron found and your own) run without anyone looking, even if a message says not to. For the network, any program can be allowed the sites the agent names. An install script can then send your files there, and Saffron can't see it. Commands you or the model refused, and more of your messages, can be sent along." The Answers view lists what was answered.
- **Residual risk:** R-109 and R-110, besides those above.

## Review

**Reviewed:** when the feature was built, 2026-12-29.

**Review by:** when a provider is added, or 2027-12-28, whichever is sooner.
