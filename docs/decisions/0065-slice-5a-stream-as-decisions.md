# 0065 — Slice 5a stream A's decisions: the review rule, review coverage of an exact tree, and Saffron's commit

**Date:** 2026-12-14
**Status:** Accepted. Points 8 and 9 follow the owner's answers ([ADR 0063](0063-slice-5-in-four-parts.md) points 9 and
10); the rest are accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)).
**Decided by:** Claude, on record (ADR 0042), pending review; except points 8 and 9, decided by Gareth Hughes, 2026-12-14:
"Ask once per project" (hooks) and "Saffron's own store" (reports), as recorded in ADR 0063.
**Amends / Supersedes:** none. Each point builds out [ADR 0052](0052-review-before-commit-and-shipped-defaults.md) and
ADR 0063 points 2, 9, 10 and 11, and changes no settled decision. (ADR 0058 point 8, `save_to`, was already amended by
ADR 0063 point 10.)
**Privacy:** screening in [feature 0020](../features/0020-slice-5a-commit.md#privacy-screening); stream A sends nothing off
the machine (the drafted message is stream B's). · **Risks:** R-071 raised and accepted by the owner (security exception,
ADR 0063 point 9); R-072 and R-073 raised and accepted on record.
**Feature:** [0020](../features/0020-slice-5a-commit.md), stream A (§1 and §3).

## Context

Stream A of 5a is the engine and git half of the Commit panel: the project's review rule, what counts as a passing
review of a tree, and the commit Saffron makes itself. It was built in e6538c2, reviewed in 86e856d, bb73850 and 66cf0cb,
re-reviewed in 8bdb8e3, and merged to `main` as 6aa3f17. The reviews raised two questions for the owner (hooks, where a
report lives), answered in ADR 0063 points 9 and 10, and one accepted on record (trusted roots, point 11). This record
collects what was built, so stream B (the panel) and 5b (push) build on it. Reviewer and infosec passed with comments.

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

   A workflow step is always fresh. A one-agent thread's turn counts only as the thread's first, because a later turn
   carries the conversation that may have steered it; re-asking for a reply is the same turn. **Trusted roots:** the agent
   and its workflow must both come from home or Saffron's own root (a one-agent thread has no workflow). A requirement
   marked "from the project" counts only the project's agent of that name. A root that is not known, including one from
   an event written before roots were recorded, is untrusted. An untrusted review is named `NotTrusted`, so the panel can
   say why it does not count. Otherwise a repository could ship a `reviewer` that always passes.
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

## Consequences

- **Positive:** a commit needs a trusted reviewer's pass on the exact tree committed, enforced in the engine. Saffron's own
  work can be committed with review once stream B draws the panel. Nothing in this stream leaves the machine.
- **Negative / trade-offs:**
  - A one-agent thread gets one review turn: a reviewer asked again in the same thread does not count.
  - Hooks that need the user's agent sockets or display fail (R-072).
  - The rule and the hooks answer are per project, so a new project starts with the default rule and is asked again.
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
