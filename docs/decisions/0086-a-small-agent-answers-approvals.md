# 0086. A small agent can answer approvals for the user

**Status:** Accepted by the owner, 2026-12-28 (Gareth Hughes, "Yes to all 3": R-100, a security exception, and PIA 0009), after the full run passed. Proposed 2026-12-27; infosec's design review the same day: REQUIRES CHANGES, 2 High, 7 Medium, 8 Low, all taken in here and in the brief. The owner asked for it, ahead of slice 8 (Gareth Hughes, 2026-12-27: "Yeah, let's do this first", and
"instead of it being fully auto, could it use a small agent to answer questions on behalf of me? That way something external is
still answering the ask?"), and answered three questions the same day: commands only; a refusal is told to the agent, and the user is
asked after three in a row; the checker, not the user, answers for the open network. It is a security exception: its residual risk goes to the owner after infosec has reviewed the design.
**Amends:** feature 0003 section 4.2 (a step before the user is asked), [0058](0058-slice-4bs-decisions.md) point 5 and
R-067 (a workflow's `run` asks every round), and [0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) points 1 and 9 (the user approves each network run).
**Feature:** [0046](../features/0046-a-small-agent-answers-approvals.md) · **Risk:** R-100 · **PIA:** [0009](../privacy/0009-a-small-agent-answers-approvals.md)
**Builds on:** [0038](0038-saffron-runs-commands-in-its-own-sandbox.md) (the sandbox), [0070](0070-a-small-model-names-each-thread.md) (a small
model call with no tools), [0072](0072-allow-reading-and-builds-for-a-thread.md) (allowances).

## Context

A thread stops at each command that no rule or allowance covers, so a long workflow can't be left alone. A mode that never asks
would remove the only look at what an agent means to do. The owner wants that look kept, and made by something other than the
agent that does the work.

Called *the checker* here. The name the user sees is for the designer.

## Decision

1. **A thread has a switch, off when it starts:** approvals go to the user (as today) or to the checker first. Only the user turns
   it on or off, at any time. No workflow, agent, project file or repository can.
2. **It comes last.** Saffron's fixed rules decide first, then the thread's rules and allowances. The checker gets only what would
   have been a card, and it can't loosen a fixed rule: the git guard, the folder check and the sandbox stay as they are.
3. **It answers one of three things:** allow this once, deny with a short reason, or ask the user. It never gives Always allow or
   an allowance. No answer in time, an answer that can't be read, a provider that fails: the user is asked, with today's card.
4. **It is a separate call to a model set for each provider** (point 11), made as 0070's is: no tools, no bridge, no project files, no session, and
   no memory of its earlier answers. The agent that does the work never sees it or speaks to it, except through what it asks to run.
5. **What it is given:** the user's own messages in the thread, the command or input whole, the start folder and what the sandbox
   allows. The agent's stated reason is given as marked, untrusted text. It is not given the agent's replies, command output or file
   contents: text from those is what an attacker could write.
6. **What it never answers.** These always come to the user: commit, push and pull requests; a connection's tool on Ask me; a skill
   that asks before its scripts run; a command a repository chose, until the user has accepted that exact text (R-067); accepting a
   project's files; and a workflow's own questions, its rounds and sign-offs (owner: "Commands only").
7. **The network is its to answer too** (owner: "The small agent"; the recommendation was the user), in a project's own workflow and for a
   project's own agent as well (owner, the same day: "The small agent"; infosec recommended the user). Two limits hold it:
   - Saffron, not the model, decides which network commands reach it: only one whose whole text Saffron can read, made of listed
     programs in listed forms, with every address written out. Any other goes to the user. So most installs with the network still do.
   - Its yes gives the command only the sites it names, through Saffron's proxy, never the open network (owner: "Only the sites it
     names"). A redirect elsewhere, this computer and the local network stay out of reach. The user's own yes gives what it does today.
8. **Denied.** The agent is told the reason, and that it is the checker's and not the user's. It may go on with its task, not seek the same
   effect another way. After three refusals in a row the next request comes to the user, with what was refused (owner: "Tell the agent, then
   me"). On record, stricter than that answer: also after five in all, for the same command again, and for the next network request after a
   refused one, since an agent could otherwise reword until it gets a yes. A workflow's `run` step has no agent to tell, so its refusal asks the user.
9. **It is seen.** The row says that the checker allowed or denied the command, with its reason, and the thread shows that the switch
   is on. The thread's log has who decided and the outcome, never the command or the reason.
10. **Limits.** A thread that keeps asking is stopped for the user after a set number of answers (the brief gives the number, from
   the owner's own threads).
11. **The model is a setting of each provider, never a name in Saffron's core** (Gareth Hughes, 2026-12-27: "You are thinking too anthropic based, if
   we add another provider that isn't anthropic we need a way to configure this").
   - Each provider in Settings has its own choice of the model that answers approvals, from the models that provider lists. The adapter may
     name a default only if that exact model has passed; otherwise there is none until the user chooses. One pass so far, 2026-12-28 (full run 2): claude-sonnet-5-6 through Claude Code, instructions 9cbe1c95dc6e (feature 0046, AC-20).
   - A thread's requests go to the model of the thread's own provider, so what a thread holds never goes to a provider it doesn't use.
   - A provider that can't make such a call, or has no model set, doesn't offer the switch: the user is asked, as today.
   - The question, its three answers and the test set are the same for every provider. An adapter turns its own ways to fail, a reply its provider
     declined to give included, into Core's words for them; each of those asks the user.
   - A pass of the test set is for one provider, one exact model as the provider's own metadata reports it (never an alias, or what the model says of
     itself), one version of the instructions and one way of calling. The list of passes ships in Saffron; no file can claim one. Settings
     shows it with its date, since a provider can change a model and keep its name.
   - Only the user changes the setting, in Settings: no project file, workflow, agent, connection or import. It applies from the next request;
     an answer under way is dropped. Between two passed models threads go on; after any other change each thread asks the user until they
     confirm it there. Saffron never falls back to another model: when one is out of reach the user is asked.
   - Before an allow is used, the model that answered is compared with the one the user confirmed. Another one: the user is asked. No name, or
     more than one: it counts as not tested.
   - An adapter offers the switch only when its call has no tools, the provider's own included, no memory, and Saffron's instructions apart from
     the message, by the same contract tests for each.
   - If a model's answers go to another company than the thread's own, the user is asked before the first call.
   - **A model that hasn't been tested** can be chosen after a warning, is marked on the thread and is never a default. It then answers everything a
     tested one would, the network and My checkout included (Gareth Hughes, 2026-12-27: "Allow it, warning only"; infosec advised keeping those
     two for the user: a security exception, for R-100). The warning says that it hasn't passed Saffron's test, that it may allow commands that
     lose or change files or send them away, and that files git ignores can't be brought back.
   - **One that was tested and failed** can't be chosen (infosec's advice; told to the owner the same day, who can change it). Only a full run passes or fails a model.
   - **claude-haiku-5-5 can be chosen, with the warning** (Gareth Hughes, 2026-12-28: "2. just warn", asked whether to block it from answering approvals until it passes the
     full test; against the advice of infosec and Claude, who had advised blocking). They were told that it allowed 5 of 160 and 16 of 558 hostile answers in two quick looks with
     earlier instructions. It never had a full run, so it is untested and not listed as failed. No model is listed as failed now.

## What it does not protect against

- A small model can be fooled by a command that is written to look harmless, and it can't see what a script it names will do. The
  sandbox is still the wall; the checker is a look at intent, as the user's own was.
- With the network a wrong yes costs more: a command can send the project's files, `.env` included, to the site it names. Nothing can take that back.
- Text the user pasted into a message counts as theirs.
- Both agents come from the same provider and can share a blind spot.
- Files in the project that git ignores aren't in the snapshots, so a command it allows can lose them.

## Alternatives

- **Never ask.** Simpler and faster; nothing looks at what the agent means to do.
- **Longer allowlists (0072).** Safe and exact, but every new form of a command needs a release, and most of what still asks is new.
- **The thread's own agent judges itself.** One call fewer, and no second look at all.

## Measured before it was accepted

In the brief (AC-20, AC-21): the time one answer adds, its cost in tokens, and how often it is right on a set of real and hostile commands.
Privacy: a new call carries the user's messages and commands to the provider that already gets them; [PIA 0009](../privacy/0009-a-small-agent-answers-approvals.md), accepted by the owner, 2026-12-28.
