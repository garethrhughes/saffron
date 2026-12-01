# 0005 — App data: SQLite for history, `.saffron/` files for definitions

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Yes" to "definitions live in `.saffron/` files"
(D-2), and "Approved" (proposal 0001). Reports under `.saffron/reports/` with a one-time offer
to git-ignore them: confirmed by Gareth Hughes, 2026-11-30 ("Confirming the above").
**Amends / Supersedes:** supersedes the settled `AGENTS.md` line "Agents, skills, workflows and
connections live inside the app". Settles the "Where app data lives" open decision.
**Amended by:** [0022](0022-blobs-per-thread.md) (blobs per thread at
`blobs/<threadId>/<sha256>`; pending review); [0027](0027-projects-and-worktrees.md) (the data
folder's `worktrees/<project>/<thread>/`; the `project` and `thread_workspace` tables in place of
`thread.workspace_json`; pending review);
[0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) (the data folder's
`snapshots/<thread>/`: a thread's snapshot store and private index) and
[0034](0034-the-snapshot-record-and-retention.md) (the `git_snapshot` table, with `n` and
`commit_id` for the plan's `seq` and `commit_sha`); both pending review
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** R-010, R-011
**Proposal:** [0001 §7](../proposals/0001-architecture-plan.md#7-app-data)

## Context

The handoff changed on 2026-11-30 to put agents, skills, workflows, schedules and connections in
`.saffron/` so they can be checked in; `AGENTS.md` still said "inside the app". Threads and their
event logs are confidential, churn constantly, and need a crash-safe append and a windowed read.

## Options Considered

- **A — Files for definitions, SQLite for history.**
- **B — Everything in the app's store** (`AGENTS.md` as it was). Nothing to check in.
- **C — Everything in files.** No fast windowed read; history one `git add` from being shared.
- **D — EF Core over SQLite.** Slower start, trimming friction, hides the write path.

## Decision

> Definitions are files: agents, skills, workflows, schedules, `connections.yml` (no secrets)
> and reports, under `.saffron/` in a project and `~/.saffron/` for every project. Saffron still
> never reads or writes `.claude/`, `.mcp.json` or another tool's files; import and export are
> the only bridges. History (threads, events, drafts, snapshots, permission rules, settings) is
> one SQLite database in the OS app-data folder, accessed with `Microsoft.Data.Sqlite` and
> hand-written repositories, WAL, one writer.

## Rationale

Definitions are meant to be shared and diffed; history is not. A database is what a 10,000-event
windowed read and a durable append need.

## Consequences

- **Positive:** a team shares workflows through git; history can never be committed by accident.
- **Negative / trade-offs:** two stores. Migrations are numbered SQL scripts with a copy of the
  database taken first, in place of the dotnet overlay's Up/Down migrations (see
  [0014](0014-tool-choices-and-rule-overrides.md)).
- **Risks:** R-010 (the database is protected only by the OS account and disk encryption), R-011
  (reports are files in the project and can be checked in).

## Related Decisions

- [0007](0007-secrets-keychain-store.md), [0011](0011-thread-model.md),
  [0016](0016-schedules-replace-no-inbox-watching.md)
