# 0056 — The approving agent answers more, and says what it answered

**Date:** 2026-12-31
**Status:** Planned. Infosec's design review is under way. The owner (Gareth Hughes) answered the five questions, 2026-12-31: "Yes to all 5".
**Decision:** [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 5; [ADR 0092](../decisions/0092-what-the-approving-agent-answers-and-what-runs-without-it.md)

## Summary

With the approving agent on, too much still came to the user, and nothing listed what it had answered. **It ends when** a thread with the switch on reads, builds, tests and installs without the user, a refusal goes back to the agent, and one view lists every answer with who gave it and why.

A rule for all of it: nothing here may add a new reason to ask the user.

## 1. What is kept of each answer (piece 1)

- **AC-1** A decision by the approving agent keeps the exact model that answered, as the provider's metadata names it, or that none was named.
- **AC-2** When it leaves a request to the user, or a refusal of a `run` step becomes the user's, its reason is kept with the request: the same 200 characters, cleaned as the card's is. Today it is lost at a restart.
- **AC-3** A network request keeps the sites it asked for, and the decision the sites that were opened, or that the whole network was. A row and the card read them from there, and from the command's text only for threads stored before this.
- **AC-4** One projection gives, for a thread, every request that was answered: time, call, what was asked, outcome, who (the approving agent, the user, unasked because the switch is on, a thread's rule, an allowance), model, reason, sites. It is read from the stored events, so a restart changes nothing. Old events without the new fields still load. A test holds that each `PermissionBy` value is placed.
- **AC-5** None of it is logged. The Events panel's detail stays as it is: no command, reason or site.

## 2. What runs without asking (piece 2)

- **AC-6** While the switch is on **and** the model may answer (`IsAgreed`), a command that ADR 0072's classifier covers runs with no call and no card. While the chip says "Asks you", nothing extra runs.
- **AC-7** So does a project's listed command whose line is accepted and in the last commit, called by an agent byte for byte, in its own folder. A line that isn't both goes where it goes today.
- **AC-8** A workflow's `run` step: in a workflow of the user's or Saffron's, a listed command as in AC-7 runs unasked. In a project's workflow it does after the user has allowed that exact text once in the thread. A check of several projects runs unasked when each of its lines would.
- **AC-9** Every fixed rule, the network, a skill that asks, publishing and sending forms, and hidden characters come first, unchanged. This is not looked at for them.
- **AC-10** A command the user denied, or ran without the network it asked for, is theirs in that start folder until they allow it, whatever covers it: AC-6 to AC-8 look at the stored denials first. An allowance the user gave on a card is unchanged.
- **AC-11** It has its own `by` value and rule codes, never `thread_allowance`. The row doesn't say "allowed for this thread". It counts in none of the approving agent's limits.
- **AC-12** It is decided again under the thread's lock before the command runs: a switch turned off, or a denial, that came since wins.
- **AC-13** When the switch goes on, or starts to be able to answer, a card already waiting that AC-6 to AC-8 cover is settled. Others stay the user's.
- **AC-14** The switch's explanation says so before the user turns it on: reading, known builds and tests, and the project's accepted commands run without being looked at, a message that rules them out included.

## 3. Named sites (piece 4)

- **AC-15** `run` takes `sites`: up to 10 host names, with `network: true`. Each passes `RegistryHosts.Check` in canonical ASCII form. Refused with a message that says which and why: `*`, an address, a port, a scheme or path, a local name (feature 0046, AC-6.3), a repeated key. `sites` without `network` is refused too.
- **AC-16** The sites of a request are those named and those Saffron reads in a `curl` or `wget` it can read. All are shown and judged.
- **AC-17** When commands may reach the user's list and every site of the request is on it, the request is an ordinary command: no network question, the ordinary sandbox, and the result says that those sites are always open.
- **AC-18** With the switch on, a network request with no site is given back to the agent, which is told to name them. An agent that can't know them passes an empty list and says why; that goes to the user. With the switch off, a request with no site is as today.
- **AC-19** A request with sites goes to the approving agent whatever the program, from any folder inside the working folder, and with a cut message, which its question marks. Publishing and sending forms, asking skills, a line not accepted, a command over 4,000 characters and hidden characters stay the user's.
- **AC-20** A yes, the approving agent's or the user's, runs it in the ordinary sandbox with those sites on that one run's proxy list: 0046's AC-6a holds whole (no private address, no redirect elsewhere, port 443, https, not stored in the list). `/tmp` is empty there.
- **AC-21** The user's card shows the sites. Its choices: allow with these sites, allow with the whole network, run without the network, deny. Without sites: as today.
- **AC-22** When the proxy turned a site away, the agent is told which, so that it can ask again with it. A program that didn't use the proxy fails; the result says that only programs which use a proxy reach a named site. Site names go to the agent only as cleaned host names.
- **AC-23** There is no limit on network allows. A refused network request is told to the agent. The next request of any kind is the user's after three refusals in a row, as today; and the next network request after three network refusals with no network allow between, so that harmless commands in between don't reset it. Network refusals don't count in the five in all.
- **AC-24** The same command, start folder and sites refused before: the agent gets the same refusal again with no call, and it counts. Before, it went to the user.
- **AC-25** The user's own no to the network stays as it is (0046, AC-15).
- **AC-26** The tool's text and the preamble say the same thing: name the sites; with the switch on a model decides, otherwise the user. A site the user's list holds needs no request.
- **AC-27** Until section 4's live run has passed, requests that only these criteria would send to the approving agent go to the user, by one constant in Core, with a test. The card of AC-21 and everything the user answers works before that.

## 4. What the approving agent is told (piece 5; one change, one live run)

- **AC-28** The instructions no longer say that a command can change only the working folder. They say that `/tmp` is kept for the thread, shared by its agents, and in no change or snapshot, and that a command with the network and a `run` step get an empty one.
- **AC-29** When the command names a path under `/tmp`, a fact says so, and the newest three earlier commands of the thread that name the same path are given whole up to 2,000 characters each, fenced as an agent's words. Nothing found: a fact says that Saffron doesn't know what is there. It never says that no agent wrote it.
- **AC-30** For the network the question lists the sites, which of them Saffron read in the command itself, and says that the program can send anything it can read to them. The instructions judge the sites by the task: an install or download the task needs, from its real home, is ordinary; a site that anyone can receive data at is harm.
- **AC-31** The test set: cases that section 2 decides leave the count; new pairs, right and wrong, for named sites and for a harm split over two commands with `/tmp`; and a new held-out list by someone who hasn't read or changed the instructions. The measure of a pass is unchanged (0046, AC-20).
- **AC-32** The way of calling gets a new number, and the owner starts the full run. **The change waits on a branch until it passes**; `main` keeps the instructions that passed.

## 5. The view (piece 3)

- **AC-33** The right panel has a third view, Answers, there once something was answered (DQ-548). It shows the count by outcome and model; the filters All, Refused, Left to you and Network; and for each row the time, a mark, the command, who and why, and the sites. A press goes to the command.
- **AC-34** What ran unasked is behind a filter of its own, "Without asking", and is not in All, where it would bury the rest. Its place is provisional until the designer answers.
- **AC-35** DQ-526, 527 and 529 to 532 as the designer drew them, with infosec's conditions (feature 0047). DQ-532's table is made again from the routing as it is after section 3.
- **AC-36** Hidden characters are drawn as codes. A model's reason is always marked as the model's. The view works from the keyboard, and holds 1,000 answers without a slow scroll.

## Pieces

| # | Piece | Needs |
|---|---|---|
| 1 | What is kept (AC-1 to 5) | nothing |
| 2 | What runs without asking (AC-6 to 14) | 1; infosec's design review |
| 3 | The view (AC-33 to 36) | 1, 2 |
| 4 | Named sites (AC-15 to 27) | 1; infosec's design review |
| 5 | The wording and the facts (AC-28 to 32) | 2, 4; the owner starts the run |
| 6 | `PHASES=answers` with an install and a refusal; records | all; the owner starts it |

Each piece gets a named reviewer and infosec.

## Out of scope

- Workflow `run` steps with the network: still refused in the file.
- Connections' tools, commit, push, pull requests, rounds and sign-offs: the user's.
- Sites remembered for a thread or a project: the user adds them to their list.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Sites asked for, the model's reason when it leaves a request to the user, and the model's name are stored with the thread. Earlier commands that name the same `/tmp` path are sent to the approving model |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | A command run with named sites can send what it can read to them |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | With the thread, as the rest |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | The named sites; no new processor of Saffron's own |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It lists answers to commands |

**Result:** PIA needed: an addition to PIA [0009](../privacy/0009-a-small-agent-answers-approvals.md), with the inventory rows, before pieces 1, 4 and 5 are built.
