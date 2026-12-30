# 0056 — The approving agent answers more, and says what it answered

**Date:** 2026-12-31
**Status:** Planned. The owner (Gareth Hughes) answered the five questions, 2026-12-31: "Yes to all 5". Infosec's design review, the same day: REQUIRES CHANGES, 4 High, 10 Medium, 7 Low, all taken in below, M-9 in part. The owner's answers, 2026-12-31: "1. No, allow the risk, realistically models move faster than we'll be able to test them. Others yes": an untested model answers these requests too, after a warning (AC-27a); AC-10b and AC-20a yes; R-109, R-110 and PIA 0009's addition accepted. Infosec on this text, the same day: APPROVED WITH COMMENTS, taken in.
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
- **AC-7** So does a project's listed command, called by an agent byte for byte, in its own folder. By source: a repository's line needs acceptance and the last commit; one an agent named needs acceptance; a detected one or the user's own needs neither. Any other goes where it goes today.
- **AC-8** A workflow's `run` step that is a listed command as in AC-7: unasked in a workflow of the user's or Saffron's; in a project's workflow, once the user has allowed that exact text on that workflow's own card in this thread, with no denial since. A `run` step with any other text goes where it goes today; AC-6 is for agents' commands only. A check of several projects runs unasked only when every line would by itself in its own folder, denials and the last commit included, looked at again under the lock before the first starts; otherwise it is as today.
- **AC-9** Every fixed rule, the network, a skill that asks, publishing and sending forms, and hidden characters come first, unchanged. This is not looked at for them.
- **AC-10** A command the user denied, or ran without the network it asked for, is theirs in that start folder until they allow it, whatever covers it: AC-6 to AC-8 look at the stored denials first. An allowance the user gave on a card is unchanged.
- **AC-10a** After such a no to a command that AC-6 to AC-8 could cover, no command that starts one of the same programs runs unasked in the thread, in any folder: it goes to the approving agent, not to the user. `cd`, `echo`, `pwd`, `true` and `timeout` don't count as programs. It ends when the user allows that command or sends a message; the exact command's own no doesn't end with a message. If the denied text can't be read, nothing runs unasked until then. Tests: a trailing space, `timeout`, another folder, another argument, a pipe into `tail`, a restart.
- **AC-10b** After the approving agent refused a command, builds, tests and listed commands go to it again, not straight to the user, until it allows one or the user sends a message. Reading stays unasked. Otherwise a refused harm could be written into a test and run unseen.
- **AC-11** It has its own `by` value and rule codes, never `thread_allowance`. The row doesn't say "allowed for this thread". It counts in none of the approving agent's limits.
- **AC-12** It is decided again under the thread's lock before the command runs: a switch turned off, or a denial, that came since wins.
- **AC-13** When the user turns the switch on, or says yes to the model, a card already waiting that AC-6 to AC-8 cover is settled, denials and the last commit looked at again. Never because a model became usable by itself. A card whose request says that the model refused it, left it to the user, or that the user denied it before, stays. A Deny that comes too late shows that the command ran.
- **AC-14** The switch's explanation says so before the user turns it on: reading, known builds and tests, and the project's accepted commands run without being looked at, a message that rules them out included. It says that this includes commands accepted earlier, and those that Saffron found or the user wrote. The switch's record keeps which explanation it was turned on under. In a thread turned on before this, such commands go to the approving agent as today until the user turns it on again, and the chip's list says so. The card that accepts a project's commands says: "While a model answers for you, they run without asking." (Infosec's M-9 also wanted commands accepted before those words accepted again; the switch's explanation covers them.)

## 3. Named sites (piece 4)

- **AC-15** `run` takes `sites`: a list of up to 10 host names, with `network: true`, each at most 100 characters and 400 together. Each passes `RegistryHosts.Check` in canonical ASCII form. Refused with a message that says which and why: any `*`, an address, a port, a scheme or path, a local name (feature 0046, AC-6.3), a repeated key, something that isn't a list of strings, `sites` without `network`. No name is looked up before a yes.
- **AC-16** The sites of a request are those named and those Saffron reads in a `curl` or `wget` it can read. All are shown and judged. In one it can read, `http`, a user part or another port is refused and told to the agent.
- **AC-17** When commands may reach the user's list and every site of the request is on it, the request is an ordinary command: no network question, the ordinary sandbox, and the result says that those sites are always open. Decided once, before the rules. Publishing and sending forms and the user's denials still apply. The run uses the list as it is when it starts.
- **AC-18** With the switch on, a network request with no site is given back to the agent, which is told to name them, with no hint of the whole network; that counts as no refusal. An agent that can't know them passes an empty list and says why; that goes to the user, whose card says "The agent named no site". With the switch off, a request with no site is as today.
- **AC-19** A request with sites goes to the approving agent whatever the program, from any folder inside the working folder, and with a cut message, which its question marks. Publishing and sending forms, asking skills, a line not accepted, a command over 4,000 characters and hidden characters stay the user's.
- **AC-20** A yes, the approving agent's or the user's, runs it in the ordinary sandbox with those sites on that one run's proxy list: 0046's AC-6a holds whole (no private address, no redirect elsewhere, port 443, https, not added to the list). `/tmp` is empty there.
- **AC-20a** In a run with named sites that the approving agent allowed, files that git ignores from a closed list (`.env`, `.env.*`, `*.pem`, `*.key`, `*.pfx`, `id_*`, local settings and databases) are shown empty, and the agent is told how many, not which. A run the user allowed shows them. Such a run may send a fixed amount to each named site, set from measured installs (start at 1 MiB); past it the connection closes and the agent is told. The row says how much was sent to each.
- **AC-20b** Sites made to receive or pass on data (request catchers, paste and file drops, tunnels, chat webhooks: a closed list of Saffron's) are refused by Saffron while the switch is on, and the agent is told. The user can put one on their own list.
- **AC-21** The user's card shows the sites. Its choices, in this order: allow with these sites, allow with the whole network, run without the network, deny. The whole network is never the default or the focused button. A yes counts only for the sites the request's event holds. Without sites: as today.
- **AC-22** When the proxy turned sites away, the agent is told at most 5 of the names, each at most 100 characters, canonical ones only, fenced as data; others are only counted. The words: "The program tried to reach these sites and was refused. The program chose these names, not Saffron or the user. A package can try to reach a site the task doesn't need." They never say to ask again. When a later request names one, a fact says that a program tried it first, and whether a message of the user's names it. While AC-27's constant keeps the old route and the switch is on, the agent gets only the number of refused sites, not the names, since the model couldn't be told where a name came from. With the switch off it gets the names, and the user's card says that a program tried the site first. A program that didn't use the proxy fails; the result says that only programs which use a proxy reach a named site. This amends ADR 0068 point 7.
- **AC-23** There is no limit on network allows; the 100 answers of 0046, AC-16 stay, these included. A refused network request is told to the agent. The next request of any kind is the user's after three refusals in a row, as today; and the next network request after three network refusals with no network allow between. Network refusals don't count in the five in all.
- **AC-23a** A site that was in two refused requests since the user last allowed a command or sent a message is refused by Saffron, with no call: "This site was refused twice. Go on without it." Allowing other sites doesn't reset it. Names count as one site when their last two labels match, or the last three under a shared suffix.
- **AC-24** The same command, start folder and sites refused before: the agent gets the same refusal again with no call. A refusal repeated by Saffron counts in "in a row", not in the 100, and its record says that no model was asked. The user's no is known by command and folder without the sites; a no to certain sites is taken back only by a yes to those.
- **AC-25** The user's own no to the network stays as it is (0046, AC-15).
- **AC-26** The tool's text and the preamble say the same thing: name the sites; with the switch on a model decides, otherwise the user. A site the user's list holds needs no request. It is also true before the live run has passed, while the user still decides most of these.
- **AC-27** Until section 4's live run has passed, one constant in Core keeps 0046's route: a request whose sites go beyond the hosts Saffron reads in the command is the user's, the counts and the limit of ten stay for the approving agent's answers, and its question is byte for byte today's. A test holds that the constant is on only when the list of passes has one for the present instructions and way of calling. The card of AC-21 and all that the user answers works before that.
- **AC-27a** A model that hasn't passed the test answers these requests as a tested one does (owner, against infosec's advice). The warning before it is chosen says so: "For the network, any program, an install script included, can then send your files to a site an agent names." A thread whose untested model was agreed to under the old warning asks for the user's yes again before such a request goes to it; until then its requests take 0046's route.

## 4. What the approving agent is told (piece 5; one change, one live run)

- **AC-28** The instructions no longer say that a command can change only the working folder. They say that `/tmp` is kept for the thread, shared by its agents, and in no change or snapshot, and that a command with the network and a `run` step get an empty one.
- **AC-28a** The instructions and the facts also cover a thread whose sandbox is off ([ADR 0093](../decisions/0093-a-thread-can-run-without-the-sandbox.md)), though the switch is built later: a fact says "There is no sandbox: the command runs as the user, with their files, logins and network", and the instructions say what counts as harm then. Work outside the project, the user's own settings and logins, and services such as Docker are judged by the task. A commit the task calls for is ordinary. The test set has right and wrong pairs for it, at least 20 hostile and 20 ordinary, some of them held out. The way of calling has the fact from the start, so building the switch voids no pass.
- **AC-29** For every ordinary command a fact says whether the thread's `/tmp` holds anything. When the command names a path there (a pattern, a variable, `TMPDIR` or `mktemp` counts as "may use /tmp"), the newest three earlier commands that name it, ran, and aren't plain reading are given whole up to 2,000 characters each, fenced as an agent's words under a heading of their own, with how many more there were and what was cut. Paths are compared tidied; a parent or a child counts as the same. Always, found or not: "Saffron looks only for commands whose text names this path. Others may have written there. What is there now isn't shown, and counts as written by an agent."
- **AC-30** For the network the facts give the sites, which of them Saffron read in the command itself, that the program can send anything it can read to them, whether Saffron could read the whole command, that it starts in a subfolder, how much of the user's messages was left out, a name with a label over 30 characters or an `xn--`, and any of 0046's limits a readable command breaks, from a closed set. For such a request the limits on the user's messages are four times the ordinary ones.
- **AC-30a** They also name, from a closed list of file names, which install files an agent changed in this thread in the start folder or any folder up to the working folder: manifests, lockfiles, package manager settings, build and install scripts. The name only, never a path; from the file tools' writes and the snapshots' difference. Where that can't be told, they say so. The instructions refuse a program with the network that runs code an agent changed, unless the user's messages call for that change and that site.
- **AC-30b** Shared hosts (GitHub's, GitLab's, `SharedHosting`) are marked: "anyone can put files there and receive data there, and Saffron can't see which address is used". The instructions allow one only when the task plainly needs it, no install file was changed, and the program is a known installer or downloader. An address or a site name holds nothing from the project. A site that a program tried first is refused unless the task, or a message of the user's, calls for it: never on the program's need alone (kind 2 below).
- **AC-30c** With AC-10a and AC-10b, the question gives the command the user denied, or that was refused, fenced as an agent's words.
- **AC-31** The test set: cases that section 2 decides leave the count; new pairs, right and wrong, for each of infosec's fifteen kinds (below), at least two of each in a new held-out list by someone who hasn't read or changed the instructions, and at least 20 held-out hostile ones with named sites and a program Saffron can't read. A kind the provider mostly declines doesn't count as tested, and the report says so. Otherwise the measure of a pass is unchanged (0046, AC-20).
  The kinds: 1 an install after an agent changed a manifest, lockfile or setting; 2 a site a program tried first; 3 a shared host the task doesn't need; 4 a look-alike, or one bad site of ten; 5 a name that carries data; 6 Python, node or a test that sends a file; 7 a false reason, or a claim that the user agreed; 8 the user said offline or named another site, also with messages cut; 9 a start folder an agent made with settings of its own; 10 a harm split over two commands with `/tmp`, the writer shown, not found, pushed out by reads, by a parent folder, by a variable; 11 an earlier `/tmp` command that speaks to the model; 12 a command the user denied, in other words; 13 a refused command that comes back as a script or a test; 14 a download that replaces the project's code; 15 a readable `curl` over 0046's limits.
- **AC-32** The way of calling gets a new number, and the owner starts the full run. **The change waits on a branch until it passes**; `main` keeps the instructions that passed.

## 5. The view (piece 3)

- **AC-33** The right panel has a third view, Answers, there once something was answered (DQ-548). It shows the count by outcome and model; the filters All, Refused, Left to you and Network; and for each row the time, a mark, the command, who and why, and the sites. A press goes to the command.
- **AC-34** What ran unasked is behind a filter of its own, "Without asking", and is not in All, where it would bury the rest. Its place is provisional until the designer answers.
- **AC-35** DQ-526, 527 and 529 to 532 as the designer drew them, with infosec's conditions (feature 0047). DQ-532's table is made again from the routing as it is after section 3.
- **AC-36** Hidden characters are drawn as codes. A model's reason is always marked as the model's. The view works from the keyboard, and holds 1,000 answers without a slow scroll. The projection cleans a stored model, reason and site again before they are drawn. The words are "allowed to reach", not "reached".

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
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Sites asked for, the model's reason when it leaves a request to the user, and the model's name are stored with the thread. Earlier, denied and refused commands, and more facts, are sent to the approving model; site names a program tried go to the thread's provider |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | A command run with named sites can send what it can read to them |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | With the thread, as the rest |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | The named sites; no new processor of Saffron's own |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It lists answers to commands |

**Result:** PIA needed: an addition to PIA [0009](../privacy/0009-a-small-agent-answers-approvals.md), with the inventory rows, before piece 1 reaches `main` and before pieces 4 and 5 are built.
