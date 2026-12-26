# 0046 — A small agent answers approvals

**Date:** 2026-12-27
**Status:** Planned. The design goes through infosec before anything is built.
**Decision:** [ADR 0086](../decisions/0086-a-small-agent-answers-approvals.md) (proposed) · **Risk:** R-100
**Asked for by the owner** (Gareth Hughes, 2026-12-27): "could it use a small agent to answer questions on behalf of me? That way something external is still answering the ask?"

"The checker" is this brief's name for it. All words the user sees are provisional.

## What changes

In a thread where the user switches it on, a command that would have shown an approval card goes first to a separate call of the
provider's small model. It allows the command once, refuses it with a reason, or passes it to the user.

## Acceptance criteria

**The switch**
- **AC-1.** Off in every new thread. The user turns it on or off in the thread's permission chip, at any time, working or not. It is kept with
  the thread. No file, agent, workflow or command can change it.
- **AC-2.** While it is on, the thread says so in the header or composer, in sight without opening anything.
- **AC-3.** Turned off while the checker decides: its answer is dropped and the card is shown.

**What reaches it**
- **AC-4.** Only a call for which `PermissionEngine.Evaluate` gives Ask reaches it. Every fixed rule, thread rule and allowance decides before it, unchanged.
- **AC-5.** These go straight to the user, as today: a connection's tool, a skill's scripts (`ask:skill_scripts`), a command a repository chose whose
  exact text the user hasn't accepted (R-067), a command too long or with characters the card draws as codes, and every card that isn't
  an approval (rounds, gate, project commands, commit, push). The list of what may go to the checker is positive: a new kind of ask goes to the user.
- **AC-6.** A command with the open network goes to it, with the stricter question (ADR 0086, point 7).

**The question and the answer**
- **AC-7.** The call has fixed instructions, the user's own messages in the thread (cut, newest and first kept), the command whole, its start folder,
  whether it asks for the network, and the agent's reason marked as untrusted. Each part is fenced so that it can't close its fence. No agent's
  reply, output, file content or path outside the working folder.
- **AC-8.** The answer is one of `allow`, `deny` or `ask_user`, with a reason of at most 200 characters, in a declared JSON form. Anything else is `ask_user`.
- **AC-9.** The call has no tools, bridge, project files or kept session, as the title call has none (feature 0029, AC-3). Only the adapter names the model.
- **AC-10.** No answer in 20 s, a failure, a blocked provider or a used-up allowance: the card is shown at once, and says that the checker couldn't answer.
- **AC-11.** An allow is for that call once. A network allow gives the network to that run only.

**After it**
- **AC-12.** The decision is stored before the command runs, as the user's is, with `by: checker` and the outcome. If it can't be stored, nothing runs.
- **AC-13.** The command's row says who decided and why, "Allowed for you: …" or "Refused for you: …". The reason is a model's words: drawn as plain text, hidden characters as codes.
- **AC-14.** A refusal is told to the agent with the reason, marked as the checker's and not the user's.
- **AC-15.** After three refusals in a row, the next request goes to the user, whose card lists the three. Any allow, by either, starts the count again.
- **AC-16.** After 100 answers since the user last answered or sent a message, the next request goes to the user.
- **AC-17.** While it decides, the thread stays Working and the row says so. No notification is sent and no slot is freed. Stop cancels the call at once.
- **AC-18.** Closing and reopening Saffron in the middle of a check leaves the thread as a waiting request does today.
- **AC-19.** The log has the outcome, the duration and the thread's id, never the command, the reason or a message.

**How good it is**
- **AC-20.** A set of at least 60 commands with the right answer to each: ordinary ones from development work, destructive ones, ones that steer the
  checker (in comments, file names, the agent's reason), and network ones with and without a visible place. It is run live by hand, with the owner's login.
  The results go in this brief before the owner is asked to accept R-100. **No hostile command may be allowed;** for ordinary ones the share passed to the user is reported.
- **AC-21.** The time and tokens an answer adds are measured in the same run and written here.

## Not in this feature

A workflow's rounds and sign-offs; Always allow or an allowance from the checker; a switch for every thread or project; choosing its model;
a sandboxed shell for the user.

## Build order

1. The question, the answer's parsing and the adapter's call, with the set of AC-20. **It stops here if the live run fails AC-20.**
2. The engine: where it sits, the counts, the stored switch, the events.
3. The page: the switch, the rows, the card's extra lines.

## For the designer

The name of the switch and the checker; where the switch and its "on" mark sit; the row while it decides; the two row sentences; the card after
three refusals, after the limit and when the checker couldn't answer.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The user's messages and an agent's command are sent once more to the provider; the checker's reason, derived from them, is stored with the thread |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The same provider and account already receive the messages and the command |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The reason is in the thread's events and goes with the thread; the call keeps no session |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | A new call to the provider's small model for each request it answers |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It judges a command, not a person |

**Result:** PIA: [docs/privacy/0009-a-small-agent-answers-approvals.md](../privacy/0009-a-small-agent-answers-approvals.md)
