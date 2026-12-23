# 0065 — Slice 5a's decisions: the review rule, review coverage of an exact tree, Saffron's commit, and the Commit panel

**Date:** 2026-12-14
**Status:** Accepted. Points 8 and 9 follow the owner's answers ([ADR 0063](0063-slice-5-in-four-parts.md) points 9 and
10); point 15 is the owner's; the rest are accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)).
**Decided by:** Claude, on record (ADR 0042), pending review; except points 8 and 9, decided by Gareth Hughes, 2026-12-14:
"Ask once per project" (hooks) and "Saffron's own store" (reports), as recorded in ADR 0063; and point 15, AC-8 parked by
Gareth Hughes, 2026-12-14 (issue #27).
**Amends / Supersedes:** none. Each point builds out [ADR 0052](0052-review-before-commit-and-shipped-defaults.md),
ADR 0063 points 2, 6, 9, 10 and 11, and [ADR 0058](0058-slice-4bs-decisions.md) point 10 (the steps-ran summary), and
changes no settled decision. (ADR 0058 point 8, `save_to`, was already amended by ADR 0063 point 10.)
**Privacy:** screening in [feature 0020](../features/0020-slice-5a-commit.md#privacy-screening); stream A sends nothing off
the machine. Stream B's draft sends the thread's diff to the thread's provider, accepted by the owner (ADR 0063 point 6);
no new party. · **Risks:** R-071 raised and accepted by the owner (security exception, ADR 0063 point 9); R-072 and R-073
raised and accepted on record. Stream B raises none.
**Feature:** [0020](../features/0020-slice-5a-commit.md), stream A (§1 and §3) and stream B (§2).

## Context

Stream A of 5a is the engine and git half of the Commit panel: the project's review rule, what counts as a passing
review of a tree, and the commit Saffron makes itself. It was built in e6538c2, reviewed in 86e856d, bb73850 and 66cf0cb,
re-reviewed in 8bdb8e3, and merged to `main` as 6aa3f17. The reviews raised two questions for the owner (hooks, where a
report lives), answered in ADR 0063 points 9 and 10, and one accepted on record (trusted roots, point 11). This record
collects what was built, so stream B (the panel) and 5b (push) build on it. Reviewer and infosec passed with comments.
Stream B, the Commit panel, the drafted message, saving a report and the commit row, was built in d7ab8f2, fixed after
review in 450cb12 and after the re-check in 16fd45e, and merged to `main` as 1f1345a; reviewer and infosec passed with
comments. Its decisions are points 11 to 15.

## Decision

1. **The rule lives in the user's settings, one per project.** The key is `review.rule.<projectId>`, never a project
   file. With no setting, the rule is the default: the shipped `reviewer` with `verdict in ["pass", "pass_with_comments"]`.
   A rule names 1 to 8 reviewers. A stored rule that cannot be read (bad JSON, or a requirement that no longer parses) is
   never met, and only setting the reviewers again replaces it. Fail closed: a false "not met" is safe, a false "met" is
   not.
2. **A condition is one line of the 4b grammar over the reviewer's own fields** (`verdict in [...]`,
   `findings_count == 0`). It is read as a reference to one step whose value is the reviewer's returned JSON, so nothing
   is evaluated as code. There is no `and`: the one-line form has none, and `all:`/`any:` belong to workflow YAML. A
   condition is at most 1,024 characters. One with a character that draws as nothing is refused, as is one that names
   the agent (`reviewer.verdict`).
3. **A repository may suggest reviewers in `.saffron/review.yml`.** It is read as every repository file is: no link on
   the way, a regular file, 16 KiB at most, UTF-8. Its id is the SHA-256 of its bytes, so a changed file is offered
   again and accepting a stale one is refused. Accepting can only add requirements the rule lacks, up to 8. A suggestion
   can never set `FromProject`; only the user's own `SetAsync` can (ADR 0063 point 11). A problem echoing the file's
   text is drawn with hidden characters visible (infosec L-1).
4. **A review covers a tree only when nothing could have changed it since.** For each requirement, the reviewer's
   newest fresh, completed execution from a trusted root speaks for it. It covers the tree when four things hold:
   - the newest snapshot before it finished is the tree under review;
   - every snapshot after it (one at least) holds the same tree;
   - no snapshot failed since;
   - that tree equals the folder's tree now.

   **What the session was given** (corrected 2026-12-23; this said "a workflow step is always fresh"). A step that starts in a new
   session, or is sent its `with:` values and task again, counts as above; so does a later round's reviewer with `context: continue`.
   A message that begins a step, or reaches one whose session never had its round, takes all of that with it (ADR 0069, amendment 7).
   Otherwise a reviewer that is retried, or sent a message, goes on in its session with only those words, and may repeat a verdict from memory. Its
   review counts only when the folder is the tree that session was last given everything on, and every snapshot since then shows that
   tree: a change put back does not count either. Otherwise the panel and a publish step show it as passed on an earlier version.
   `step_started` records `resumed` (true or false) on a step that starts again, and `step_finished` records `session_began: true` on a
   workflow's step whose session began and that did not complete. Where what the session was given isn't known, the review does not count and shows as not reviewed: a step recorded as begun with only words, which none now is, a
   step an older build retried, and a `context: continue` reviewer whose later round was cut off by a kill (a `fresh` one's session is that
   round's own, so it counts). An older pass never counts in its place. A one-agent thread's turn counts only as the thread's first, because a later turn
   carries the conversation that may have steered it; re-asking for a reply is the same turn. A first turn whose end was never stored is
   still a turn before. **Trusted roots:** the agent
   and its workflow must both come from home or Saffron's own root (a one-agent thread has no workflow). A requirement
   marked "from the project" counts only the project's agent of that name. A root that is not known, including one from
   an event written before roots were recorded, is untrusted. An untrusted review is named `NotTrusted`, so the panel can
   say why it does not count. Otherwise a repository could ship a `reviewer` that always passes.
   *Known limit (accepted on record, 2026-12-23):* in a thread of a build before this one, a later round's step that a message began with
   words alone left no mark, so its review still counts. It needed `context: continue` and a stop exactly between two steps.
5. **The file list is what changed from the reviewed tree to the folder now.** The base is the thread's first snapshot,
   or after a commit the reviewed tree that commit recorded. If a hook changed the last commit, paths the commit already
   holds as the folder has them are dropped; files the commit left out are still listed. Listing from the commit's tree
   was rejected: in My checkout it would offer for ever the files that were untracked before the thread. The state
   lists at most 500 files and counts the rest. A commit takes at most 10,000 (`TooManyFiles` past that).
6. **The commit runs in a fixed order, under two gates.** First the thread's `SnapshotGate`. Then a per-work-tree folder
   gate, held for the whole commit; every turn of any thread waits on it before it is given that folder (infosec
   re-review L-4). Under both:
   - the thread must not be Working;
   - no other thread may be working in the same folder (`AnotherThreadWorking`);
   - the tree must equal the one the user saw (`TreeChanged`);
   - there must be files;
   - the rule must be met (unless waived);
   - the hooks answer must be given where a hook would run.

   Then git runs, and after staging the folder is captured again and must still make the reviewed tree (`StillTheTree`,
   else unstaged and `TreeChanged`; R-073). The events are written only after git succeeds. A commit that git made but
   the thread could not record is logged as an error and found as committed at the next look.
7. **Git does the commit with the user's identity, signing and filters, and nothing else of theirs is assumed.**
   - **Before staging** (any failure refuses):
     - the configuration scan (an include, `core.worktree` or too many filter drivers is `RepositoryUnsupported`);
     - a linked worktree's link is intact;
     - `HEAD` is on a branch, the thread's branch for a worktree (`NotOnBranch`), and has a commit (`NoCommits`);
     - no unmerged entries (`Conflict`);
     - nothing already staged (`AlreadyStaged`);
     - an in-tree hooks folder matches the thread's baseline fingerprint when hooks are to run (`HooksChanged`);
     - a hooks path that is the work tree's root is refused.
   - **Staging** passes the paths NUL-separated on stdin with `--literal-pathspecs` and `--pathspec-from-file=-`, so no
     path is read as a pattern or an option. Missing paths are staged as removals. Staged names outside the list are a
     backstop refusal.
   - **Any refusal after staging unstages** the listed paths (`reset` to `HEAD`, never touching the work tree), whatever
     happened to the caller's token.
   - **The commit** is `commit -q --cleanup=verbatim -F -`: the message as the user wrote it, on stdin, with no identity
     or signing option.
   - **"Changed by hooks"** compares the raw staged diff (`diff --cached --raw --no-abbrev`) with the commit's
     (`diff-tree --raw` from the old `HEAD`). Any difference, or a comparison that fails, is `changed_by_hooks` (R-073).
   - **Both trees are recorded:** the tree git really made, beside the reviewed snapshot tree, which the next commit's
     list starts from.

   Git's reason is shown in one line with control and format characters dropped, and is never logged.
8. **Hooks are asked about once per project** (owner, ADR 0063 point 9; R-071, a security exception).
   - The answer (`run`/`skip`) is kept in `commit.hooks.<projectId>`, never a project file. An unreadable answer counts
     as never asked.
   - **On skip**, `--no-verify` is passed and the runner keeps its own `core.hooksPath=/dev/null`, so no hook runs,
     including `post-commit` and staging's `post-index-change`.
   - **When to ask:** `HooksNotAnswered` refuses a commit only when an executable `pre-commit`, `prepare-commit-msg`,
     `commit-msg`, `post-commit`, `reference-transaction` or `post-index-change` would run. A hooks folder that cannot be
     read counts as one that would run.
   - **Flagged whatever the answer:** files under an in-tree hooks folder, or any `.gitattributes`
     (`TouchesHooksOrAttributes`, infosec L-2).
9. **A workflow's report lives in Saffron's store** (owner, ADR 0063 point 10). The path is
   `<data>/reports/<thread>/<date>-<id>.md`, and it goes when the thread is deleted. Otherwise a report written after the
   reviewer would void the review. `save_to` is refused when the workflow loads, with a sentence saying to delete the
   line. Agents, the provider and the `report_written` event get only the file name, never the data folder's path.
   Saving a report into the project is the user's action (stream B).
10. **Two events: `commit_made` and `review_waived`.**
    - `commit_made` holds:
      - the commit, its tree and the reviewed tree;
      - the branch and the message, for the transcript's commit row;
      - the covering reviews (agent, execution, step) or `without_review`;
      - `hooks_ran` and `changed_by_hooks`.
    - `review_waived` names the tree. It is written in the same flushed command, before `commit_made`, only when the user
      chose "Commit without review".
    - **The event log never shows the message**, the branch or a path. It shows the short commit, the number of reviews,
      the flags and the message's length.
    - The app log holds only codes and counts.

### Stream B, as built (2026-12-14)

11. **The message is drafted by one tool-less, text-only call** (AC-4; ADR 0063 point 6).
    - **The call:** the thread's provider on its small model (`IProvider.SmallModelAlias`, else the thread's own model),
      with no tools granted; a runtime that starts a tool anyway gets no draft. Every permission request is denied.
    - **Its own place:** a scratch folder and provider state directory made for the one call under a fresh key, never
      the thread's. Both, with the runtime's session, are deleted when the call ends, whatever the outcome; a crash's
      leftovers are swept at the next start as folders of no thread.
    - **The diff as data:** what the commit would take (from the first snapshot, or the last commit's reviewed tree, to
      the folder now), fenced one backtick longer than its longest run (three at least), after instructions that say it
      is data. At most 100 files' patches and 32 Ki characters; past that it is cut at a line with "(The diff is cut
      here.)" and the files left out are counted.
    - **Patience:** 60 s from start to reply; a timeout, a refusal, a blank reply or nothing to commit is no draft, and
      committing never waits on it.
    - **The reply** is cleaned: characters that draw as nothing or reorder a line become U+FFFD (line breaks and tabs
      kept), a code fence around it is unwrapped, and it is cut to a commit message's length.
    - **The log** holds sizes and codes only, never the diff or the reply.
12. **The draft is asked for only while the Commit panel is shown** (review of stream B, Major 1).
    - The panel is shown when the user opens it, or on its own when a thread seen working reaches Done with a commit to
      offer (AC-3). A thread opened already Done does not open on it, and selecting a thread never sends its diff.
    - At most one draft per tree; a draft never replaces what the user typed.
    - **A stale draft is dropped:** each request belongs to a round, and a new tree (or the thread working again) starts
      another, so a late reply for an old tree is discarded and an untyped box emptied.
    - Disposing the panel cancels a draft in flight.
13. **Saving a report into the project is the user's action, from the panel** (AC-13; ADR 0063 point 10).
    - **The report** is named by its bare file name only (no separator, no `.` or `..`, no NUL) and read from the
      thread's own folder of Saffron's store. It is opened beneath that folder without following a link and without
      blocking, and must be a regular file within the file view's size, so a link, pipe or device in its place is
      refused.
    - **The folder** is relative to the working folder. Under `.saffron/` only `reports` (and below it) may be named; a
      `.saffron` anywhere else in the path, or a NUL, is refused. The rest of the policy (rooted paths, `..`, `.git`,
      links, folders the thread may not write, never replacing a file) is `ReportFile.WriteAsync`'s.
    - **Gates:** the thread's snapshot gate, then the work tree's folder gate, keyed by the work tree as a commit and a
      turn key it, so a report is never written into a tree being committed (infosec re-check, N-2).
    - **One at a time:** the panel holds a busy guard, so a second save asked for while one runs is not started.
    - A Scratchpad thread has no project to save into. The log holds the outcome and size only.
14. **The panel, the commit row and the steps-ran summary.**
    - **Where it shows:** the Commit panel takes the Changes view's place (DQ-210); View the whole diff goes back to the
      diff, and Commit in the header returns.
    - **The warnings** (the waiting sentence, the hooks line, the attributes line, a refusal, the committed line) sit in
      one status strip over the footer that never scrolls away; the body above scrolls in what is left (DQ-225, review
      Major 4).
    - **The rule editor** is one `agent: condition` line per reviewer (DQ-218). A line starting `project ` marks a
      project's own agent. That mark is read only from what the user types; a repository's suggestion is accepted
      through the engine and can never set it (point 3).
    - **The Windows and Mac head** (`src/Saffron.App`) registers the commit service and the drafts as the Linux head
      does.
    - **The steps-ran summary** (AC-7; ADR 0058 point 10; DQ-223), in the panel and under the commit row, lists only
      executions that started after the thread's last `commit_made`, so a second commit does not list the first's steps.
      A reviewer the rule names that never ran comes first ("didn't run"); then each step, by its workflow step id or a
      one-agent thread's agent, its newest run speaking for it: ran (on this tree, with no failed snapshot since),
      ran on an earlier version, or failed. An invalid output is left out. Names only, never a step's output.
15. **AC-8, "Run another workflow on this thread", is parked** (owner, 2026-12-14; issue #27). It needs a thread to hold
    more than one workflow copy, and today a thread has one `thread_workflow` row.

## Consequences

- **Positive:** a commit needs a trusted reviewer's pass on the exact tree committed, enforced in the engine. Saffron's own
  work can be committed with review from the Commit panel. Only the draft's diff leaves the machine, to the thread's
  own provider, and only while the panel is shown.
- **Negative / trade-offs:**
  - A one-agent thread gets one review turn: a reviewer asked again in the same thread does not count.
  - Hooks that need the user's agent sockets or display fail (R-072).
  - The rule and the hooks answer are per project, so a new project starts with the default rule and is asked again.
  - A diff past 32 Ki characters or 100 files is drafted from its start only.
  - A thread runs one workflow until issue #27 (AC-8) is built.
- **Risks:**
  - **R-071** (owner-accepted): on "run", hooks run work-tree files an agent could write, outside the sandbox. A
    `.gitattributes` filter runs at staging.
  - **R-072:** signing or hooks needing the user's environment fail closed.
  - **R-073:** a change between the second look and `git commit`, or a hook's own change, is committed. It is recorded as
    `changed_by_hooks`.

## Related Decisions

[0012](0012-git-snapshots-and-publish.md), [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md),
[0042](0042-what-comes-to-the-owner.md), [0052](0052-review-before-commit-and-shipped-defaults.md),
[0058](0058-slice-4bs-decisions.md), [0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md),
[0063](0063-slice-5-in-four-parts.md).
