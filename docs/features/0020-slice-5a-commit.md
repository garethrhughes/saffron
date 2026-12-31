# 0020 — Slice 5a: the review rule and the Commit panel

**Date:** 2026-12-14
**Status:** Built (2026-12-14): streams A and B merged; reviewer and infosec passed with comments; AC-8 parked, issue #27
([ADR 0065](../decisions/0065-slice-5a-stream-as-decisions.md)).
**Source:** Manual: Gareth Hughes, 2026-12-14, "Lets look at slice 5", then "Yes" to writing the ADR and 5a's brief. The
decisions are in [ADR 0063](../decisions/0063-slice-5-in-four-parts.md) points 1, 2 and 6, with the review rule from
[ADR 0052](../decisions/0052-review-before-commit-and-shipped-defaults.md).
**Builds on:**
- [ADR 0031](../decisions/0031-snapshots-live-in-saffrons-own-store-per-thread.md): the store's whole-thread file list.
- [ADR 0035](../decisions/0035-the-changes-panel-as-built.md): the panel's parts, and the Commit bar left out.
- [ADR 0058](../decisions/0058-slice-4bs-decisions.md) point 10: the steps-ran summary.
- Feature 0018: Feature cycle.

**Frames:** `WsDone` (the Commit panel); `ChangesPanel` (the header slot it swaps).

## Summary

When a thread finishes, its right panel switches from Diff to Commit. The panel lists every file the thread changed,
with a commit message drafted from the diff that you can edit. Saffron makes the commit itself, with your git
identity, in the thread's work tree. A project has a review rule: commits wait until a named reviewer has passed the
exact tree being committed, or you choose "Commit without review", which asks and is recorded. Nothing leaves the
machine except the one drafting call to the thread's provider. Push and pull requests are 5b and 5c: in this part
their controls are drawn off, each with its reason.

## Scope

**In scope:**
- the review rule in your own settings: per project, agents and their pass condition;
- the shipped `reviewer` as the default for a new project;
- a repository's suggested rule, which binds only when you accept it and can only add reviewers;
- what counts as a passing review of a tree;
- the Commit panel;
- the drafted message;
- the commit itself;
- "Commit without review";
- the steps-ran summary;
- "Run another workflow on this thread";
- the events these write.

**Out of scope:**
- push and "Push the branch" (5b);
- the `publish` block (5b);
- pull requests, checks and removing the worktree (5c);
- many threads (5d).

## Acceptance Criteria

- **AC-1:** A project has a review rule in the user's own settings, never a project file. It names one or more agents
  and the condition each must return, e.g. `verdict in ["pass", "pass_with_comments"]`. A new project's rule names the
  shipped `reviewer`. A repository's `.saffron/review.yml` (or the name the design gives it) may suggest a rule. It
  binds only when the user accepts it, and it can only add reviewers to the user's rule. A suggestion can never name an
  agent from the project's own `.saffron/`; only the user can add such a requirement, marked "from the project"
  ([ADR 0063](../decisions/0063-slice-5-in-four-parts.md), point 11). The suggestion's text is shown with hidden
  characters made visible, and a condition with one is refused.
- **AC-2:** **A review counts for the exact tree it saw.** It counts when a reviewer agent named in the rule returned a
  passing value over a tree whose snapshot equals the tree to be committed. That review may be a workflow step on the
  same tree, or a reviewer run in a fresh session. Any later change to the tree voids it. Saffron records which review
  covered a commit. **A review counts only from a trusted root** (ADR 0063, point 11): the reviewer's definition and
  the workflow that ran it come from the user's home `~/.saffron/` or Saffron's own root, never the project's
  `.saffron/`, unless the requirement is marked "from the project", which counts only the project's agent. An
  untrusted review shows as `NotTrusted`. A step that recorded no root (an older event) is not trusted.
- **AC-3:** When a thread reaches Done with changes, the right panel switches from Diff to Commit (`WsDone`). It can
  also be switched to by hand. The panel shows:
  - the file list, from the store's whole-thread list, with A/M/D marks (since feature 0057, only what still differs from
    `HEAD`, whoever committed the rest). A changed file that no snapshot holds as it is (ignored though tracked, or too
    large) is never in the list or the commit: the panel names it when Saffron
    sees that it changed (0057, AC-1);
  - "View the whole diff";
  - the message box;
  - "Drafted from the diff. Edit it before you commit.";
  - the three switches (push, pull request, remove worktree), drawn off with their reason ("Comes in a later
    update" wording from the design);
  - "Saffron runs git here, not the agent";
  - the commit button.
- **AC-4:** **The message is drafted by one model call** over the thread's diff: the thread's provider, its small
  model, no tools. It is shown as a suggestion in an editable box, and editing replaces it. If the call fails, the box
  is empty with one sentence saying the draft couldn't be made. Commit still works with a message you type. The draft
  is not logged.
- **AC-5:** **Commit is enabled only when the rule is met** for the current tree and the message isn't empty.
  Otherwise the bar says what it waits for. "Commit without review" is offered, asks in a dialog, and records an event
  naming the tree and that no review covered it.
- **AC-6:** **The commit is made by Saffron**, never an agent:
  - in the thread's work tree, on the thread's branch;
  - with the user's `user.name` and `user.email` from git, with no override;
  - with exactly the files in the list;
  - with no signing changed: the user's git config applies;
  - with the user's hooks run only when the project's answer says so (AC-12);
  - only while the folder still makes the reviewed tree once the paths are staged, and the same branch is at the commit it was at
    when the panel was read, with the same files to commit (feature 0057), else refused `TreeChanged` with nothing left staged; and never while another thread is working in the same folder (`AnotherThreadWorking`).

  A failure, such as a hook refusing, no identity, a conflict (unmerged entries included) or a locked index, shows
  git's own reason in one sentence and changes nothing in the thread. Git arguments appear only in `src/Saffron.Git` (`GitArgumentsTests`).
- **AC-7:** After a commit, the thread shows a commit row in the transcript with the short hash, the message's first
  line and the steps-ran summary (0058 point 10). The panel shows the committed state. A further change in the thread
  makes the panel offer a new commit, which needs a new review.
- **AC-8:** "Run another workflow on this thread" keeps the thread and its worktree, and starts a fresh copy of the
  chosen workflow at step 1 with the history as context. **Parked (owner, 2026-12-14): issue #27.**
- **AC-9:** A Scratchpad thread, or one whose folder is not a git repository, has no Commit panel. The Diff panel stays,
  with one sentence saying why.
- **AC-10:** The event log gains `commit_made` (the hash, the tree, the review that covered it or "without review",
  whether the user's hooks ran, and whether a hook changed what was committed). Its tree is the one git made; the
  reviewed snapshot tree is kept beside it, and the next commit's files are counted from it, less any a hook already
  committed. Also `review_waived`. No message text, file contents or diff is logged; the event holds the message, as the transcript
  shows it.
- **AC-11:** The geometry check passes against `WsDone` at 1440x900 and at the minimum window, within 1 px.
  Accessibility: every control has a semantic name and is reachable by keyboard.
- **AC-12:** **The user's hooks are asked about once per project** (ADR 0063, point 9). The commit state says whether
  any executable `pre-commit`, `prepare-commit-msg`, `commit-msg`, `post-commit`, `reference-transaction` or `post-index-change` would run.
  While it would and the project has no answer, the commit is refused `HooksNotAnswered`. The answer (run / skip) is
  kept in the user's own settings, never a project file. On "skip", git commits with every hook skipped and
  `commit_made` says so. A hooks folder inside the work tree runs only while it is as it was when the thread started
  (its baseline snapshot); a hooks path that is the tree's root is refused as an unsupported repository, and agents
  may not write anywhere a hooks path points inside the tree. Whatever the answer, the commit state says when the files to
  commit include anything under the hooks folder or a `.gitattributes` file (`TouchesHooksOrAttributes`), and no turn is
  given the folder while a commit is being made in it.
- **AC-13:** **A workflow's report is written in Saffron's own store** (`<data>/reports/<thread>/`, ADR 0063, point
  10), never in the project; it goes when its thread is deleted. `save_to` is no longer part of a workflow and is
  refused with a load problem. Agents and the provider are given only the report's file name, never the data folder's
  path. Saving a report into the project is the user's action (stream B).

## 1. The review rule (engine)

Where the user's settings live, follow the toolchain-folders setting ([ADR 0059](../decisions/0059-the-sandbox-mounts-named-toolchain-folders-read-only.md)):
the user's own settings, never a project file. Evaluating "passing" uses the 4b condition evaluator over the
reviewer's returned JSON. "The same tree" means the snapshot's tree id equals the work tree's current snapshot.

## 2. The Commit panel (UI)

The panel reuses ADR 0035's parts and swaps the header slot and the body. It follows `WsDone`. Where the frame is
silent, the gaps go to the designer as questions (§6) and are built provisionally.

## 3. The commit (Git)

The commit is `git add` of exactly the listed paths, then `git commit -F -` with the message on stdin, in the work
tree. It runs through the existing git runner with its guards: the config scan before running (ADR 0028) and the
version checks.

## 4. Tests

| AC | Tests |
|---|---|
| AC-1, AC-2 | `ReviewRuleTests` (Core): the default rule, a suggested rule accepted and refused, adding only, the same-tree rule, a later change voiding it, a workflow step counting |
| AC-3 to AC-5, AC-12 (panel) | `CommitPanelTests` (UI), with the fake engine: files, each reviewer in plain words, the draft (and never over typed text, and when the UI thread runs the state later), Commit only when the rule is met and the message is not empty, Commit without review behind its dialog, the hooks question once, the hooks and attributes lines, one line per refusal |
| AC-3, AC-7, AC-9 (thread) | `CommitInThreadTests` (UI): the header says Commit, View the whole diff and back, a thread seen working opens on its commit, one opened Done does not, a Scratchpad or non-git thread keeps the diff, the commit row |
| AC-4 | `Integrated/CommitDraftTests` (engine, real git): one call, no tools, the small model; the diff fenced as data (a longer fence when it holds one), cut at 32 Ki characters with a note; a failure, a blank reply or nothing to commit gives no draft; a fenced reply unwrapped; no session or folder left; neither diff nor draft logged. `CommitInThreadTests`: disposing the thread view cancels the draft it asked for. `PartsTests` (adapter): the small model is the adapter's |
| AC-7 | `Integrated/CommitTests`: the commit row live and on reopening; without review in its row; the state names the project; which steps ran, in the state and kept in the row; a hidden character in the first line drawn as U+FFFD. `StepsRanTests` (Core): each step's newest run on these changes, changed since, failed, a rule's reviewer that never ran first, a one-agent thread, a failed snapshot after a step, an invalid output left out, no snapshot after a step, only steps since the last commit. `Integrated/CommitTests`: after a commit, the steps before it are not listed again. `CommitPanelTests`, `CommitInThreadTests` (UI): the steps line in the panel and under the row |
| Major 1 (review of stream B) | `CommitInThreadTests.A_done_thread_opened_with_the_panel_closed_sends_no_diff_for_a_draft`, `Opening_the_commit_asks_for_the_draft`; `CommitPanelTests`: no draft while not shown, once when shown, cancelled on dispose; a draft cleared when the thread works again or the tree changes, a late draft dropped, a typed message kept |
| AC-6 | `CommitTests` (Git, against a real temp repository): identity, exact files, a hook refusing, no identity, a locked index, unmerged entries, the second look after staging; `GitArgumentsTests` extended; `Integrated/CommitTests` (engine): `TreeChanged` after staging, `AnotherThreadWorking`, a Send under the gate |
| AC-2 (roots) | `ReviewCoverageTests`, `Integrated/CommitTests`: a project reviewer and a project workflow are `NotTrusted`; a "from the project" requirement; `ShippedWorkflowReviewTests`: Build with review and Feature cycle reach a met rule end to end |
| AC-12 | `CommitTests` (Git): what will run, the husky folder, a planted hook, a root hooks path, a link; `Integrated/CommitTests`: not answered, skip, run kept across a restart, a re-staging hook recorded |
| AC-13 | `ReportStepTests`, `ThreadFileViewTests`, `WorkflowParserTests` (`save_to` refused); `Integrated/ReportSaveTests`: the default `.saffron/reports`, another folder made, a taken name never replaced, refused folders (`..`, absolute, `.git`, `.saffron` and its definitions, a nested `.saffron`, a NUL, a link, a hooks folder the thread may not write), a report it never wrote, a linked one, a pipe, a path inside the reports folder or another thread's report, a Scratchpad thread with and without a report, a save that waits while a commit holds the work tree (infosec N-2). `CommitInThreadTests.Save_report_names_the_report_by_its_file_alone` (UI to the engine's contract, infosec M-1); `CommitPanelTests`: the folder and name passed, one save at a time |
| AC-8 | Parked (owner, 2026-12-14): issue #27. Run another workflow on this thread needs a thread to hold more than one workflow copy (one `thread_workflow` row per thread today) |
| AC-9 | `CommitInThreadTests` (UI); the engine's `CommitUnavailable` states in `Integrated/CommitTests` |
| AC-10 | Log-capture tests: no message, diff or contents |
| AC-11 | `check-geometry.sh`: `WsDone` (8 boxes, three themes; y judged from the panel's top, DQ-221) and `WsDoneMinimum` (a guard written from DQ-71, DQ-81 and DQ-91) on the `changes-ws-done` fixture; `WsDoneWarnings` and `WsDoneWarningsMinimum` (the warnings over the footer) on `changes-ws-done-warnings`; `CommitRowLong` and `CommitRowLongMinimum` (a commit row with its longest content) on `commit-row-long`; within 1 px. `GeometryComparisonTests`: a box judged from an anchor |

Tests wait on definite signals, never on time ([ADR 0056](../decisions/0056-tests-wait-on-definite-signals.md)).

## 5. Streams

| Stream | Scope | Depends on |
|---|---|---|
| A | §1, the review rule and its evaluation, events; §3, the commit in `Saffron.Git` | — |
| B | §2, the Commit panel, the draft call, "Commit without review", the commit row, Run another workflow | A's contracts |

A starts first; B starts once A's contracts are fixed.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The commit carries the user's git name and email, which are already in their git config, into a commit in their own repository on this machine. Nothing is sent anywhere in this part |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The commit-message draft sends the thread's diff to the thread's provider, which already holds the code from the run; the owner accepted it (ADR 0063 point 6) |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The commit is in the user's own repository; events are kept as any thread's are |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The draft uses the thread's existing provider; no new party |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | The draft summarises code changes, not people |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md). The existing
assessment already covers the project's code and history reaching the provider during a run, and the user's identity in
their own repository. 5a adds only the draft call's diff and the commit event. The PIA and the data inventory gain rows
for both when 5a is built.

## Risks

- **A review voided by a later change goes unnoticed.** The same-tree rule is enforced in the engine, not in the UI.
- **A repository's hooks run on commit** (R-071). They run only when the user has said yes for that project
  (AC-12); otherwise they are skipped. The agent never commits.

## 6. Open Questions (for the designer)

These go in the designer note. Each is built provisionally until answered.
- Where the review rule is shown and edited: Settings › Projects, a project's page, or both. What a suggested rule
  from a repository looks like when offered.
- The Commit bar's waiting state: what it says while no review covers the tree, and where "Commit without review"
  sits.
- The "Commit without review" dialog's wording.
- The off switches' reason line in 5a ("Comes in a later update" or similar).
- The commit row in the transcript after committing.

Asked as built in stream B (2026-12-14), each provisional until answered:

- DQ-210: the header's button reads Commit while the thread offers a commit (as WsDone draws it); its design id stays the Changes
  button's. The panel shows the Commit panel in the Changes view's place until View the whole diff; Commit in the header goes
  back. What the panel shows when everything is committed ("Nothing left to commit." and the committed line). At most 8 file
  rows, then "and N more files". Sentences for why a thread offers no commit.
- DQ-211: each reviewer of the rule in plain words under the switches ("reviewer passed these changes", "infosec hasn't
  reviewed these changes", "… passed an earlier version; the files changed since", "… reviewed them, but from this project,
  not trusted", "… didn't pass these changes"), ok or warn; the waiting sentence "Commit waits for the review rule." in a strip
  over the footer.
- DQ-212: the draft's lines: "Drafting a message from the diff…", "Saffron couldn't draft a message. Write one to commit.",
  "Saffron commits this message as it is." The box is WsDone's 122 fixed; a longer message scrolls inside it.
- DQ-213: "Commit without review" is a ghost text button left of Commit, shown only while the rule is not met; its dialog:
  "Commit without review?" with the body that it is recorded, Cancel and a danger "Commit without review".
- DQ-214: the hooks question as a three-button dialog (Cancel, Skip my hooks, Run my hooks), asked at the first commit whose
  hooks would run; the warn line "Your git hooks run on this commit, outside Saffron's sandbox." whenever they will, and a
  line when they are skipped.
- DQ-215: the warn line when the changes include hooks or a `.gitattributes`.
- DQ-216: the three switches drawn off at half strength with "Comes in a later update", not focusable; Commit says Commit.
- DQ-217: the commit row: the Retried divider's look with an ok tick, "Committed a1b2c3d", the first line (72 characters),
  the branch in mono, "without review" and "A hook changed this commit." in warn; the committed line in the panel.
- DQ-218: the rule in the panel under the reviewers: "Review rule", the reviewers in one line, Change opening a box of one
  reviewer a line (`agent: condition`, `project ` before a project's own agent), Save rule and Cancel; the repository's
  suggestion as a line with Refuse and Accept.
- DQ-219: saving the workflow's report from the Commit panel: a folder field (`.saffron/reports` first), Save the report, and
  the line it says. No dialog draws a text field yet.
- DQ-220: one sentence for each refusal, git's own reason after it where git gave one.
- DQ-221: WsDone's strip is 44.5 high and Main's 46; this build's is 42.4, so the panel starts 2.1 higher.
- DQ-222: Run another workflow on this thread: **parked (owner, 2026-12-14): issue #27.** The steps-ran summary is built
  (owner, 2026-12-14), see DQ-223.
- DQ-223: the steps-ran summary (proposal 0003 C), in words, not marks: "Steps: infosec didn't run, developer ran, reviewer ran
  on an earlier version." In the Commit panel under the rule's reviewers, and under a commit's row with its marks
  ("without review · A hook changed this commit."); each step named by its workflow step id, or by its agent in a one-agent thread.
  Only steps that started after the thread's last commit are listed, so a second commit does not list the first commit's steps
  as "ran on an earlier version" (decided on record, 2026-12-14, re-check of stream B).
- DQ-224: the commit row's first line takes the room left and is cut at its end; the branch is at most 200 wide and cut in the
  middle; the marks moved from the line to the note line under it (review of stream B, Major 3).
- DQ-225: the panel's warnings (the waiting sentence, the hooks line, the attributes line) all sit over the footer, so the body
  above them scrolls in what is left; at 960 by 640 with all three, the message box is the part that scrolls (Major 4).
