# 0030 — The git guard: agents' commits, pushes and pull requests are refused, and so is anything Saffron cannot read

**Date:** 2026-12-01
**Status:** Accepted on record (ADR 0042), 2026-12-03. Earlier: Proposed. Taken by the architect and the developer agents while designing and building
slice 2c (O-11, D-23 to D-25, X2c-B1, X2c-B2, review fixes B1, B2, R2-1, R2-2, R3-1, R4-2) and
**pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes accepted the brief on 2026-12-01: "Accept, run overnight-style", and
with it the brief's default: refuse `git commit`, `git push` and `gh pr` when unsure. The definition
of "unsure" below is pending review.
**Amends / Supersedes:** amends [0025](0025-slice-2b-permissions-and-approval.md) point 1: a fixed
rule (`fixed:git_publish`, `fixed:git_unsure`) runs after the unsandboxed and background checks and
before the thread's rules, in every thread, so an exact Always-allow rule cannot let a commit
through. Refines [0012](0012-git-snapshots-and-publish.md)'s "agents are denied `git commit`, `git
push` and `gh pr` by rule" and records R-003's treatment.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (no new data; a refused command is
recorded as 2b's denials are) · **Risks:** R-003 changed; R-034 touched; all pending the owner
**Proposal:** none; feature [0004](../features/0004-slice-2c-projects.md) section 6, check V2c-10,
12.1, and review fixes 12.3 (B1, B2, rounds 2 to 4)

## Context

[0012](0012-git-snapshots-and-publish.md) says agents never commit or push. AC-5 asks that `git
commit`, `git push` and `gh pr` be refused in any spelling (compound, `-C`, `--git-dir`, `sh -c`, an
alias) with no Allow offered, and refused when Saffron cannot tell. 2b learned that lists of
dangerous names leak: three review rounds stretched its prefix rules (corrections log 16, 18, 19). 2c's
first guard was a denylist of subcommands with everything else asked, and four review rounds found
it leaking the same way: `export GIT_DIR=…; git` (log 23), `PATH=…`, `HOME=…`, shell functions and
`./git` (27), pointing git at an agent-written repository with `-C`, `--git-dir` or `cd` (29), and an
agent-made `.git` where there is no repository (30).

## Options Considered

### Option A — A positive list: only provably plain git goes on to the user; the rest is refused
- **Summary:** a command that mentions git or a forge CLI must be a plain built-in git command, with
  options from a known-safe list, or it is refused.
- **Pros:** an unknown form fails closed; false refusals are cheap (the agent rephrases or uses a
  file tool); the sandbox, not the guard, is the lock.
- **Cons:** refuses harmless commands (`grep -rn "git push" docs/`, `git -C sub log`).

### Option B — A denylist of publishing subcommands; everything else asks (the first build)
- **Cons:** each review round found a new spelling; the user can be asked to allow a form that runs
  another program.

### Option C — A shell parser that agrees with bash in full
- **Cons:** a second interpreter that must match the CLI's shell; any disagreement is a command run
  unasked. Rejected as 2b rejected one for rules.

## Decision

> `GitGuard`, pure code in Core, reads every command an agent asks to run. If it mentions `git`,
> `gh`, `hub` or `glab`, each mention must be a plain built-in git command with known-safe options;
> a publishing or commit-making one is refused `fixed:git_publish`, anything else it cannot prove
> plain is refused `fixed:git_unsure`. Neither offers Allow or raises a card. The sandbox's read-only
> git folders, no network and the git pin are the lock; the guard tells the agent plainly and records
> the attempt.

1. **Four layers.** (1) The guard, in the hub, every thread, before thread rules. (2) The CLI's deny
   rules `Bash(git commit:*)`, `Bash(git push:*)`, `Bash(gh pr:*)` (V2c-10: they catch plain and
   compound forms before the hub; `git -C . push` reaches the hub, where the guard refuses it). (3)
   No writes to any git folder from a command, in any spelling
   ([0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) point 3). (4) No network for
   commands (O-11): no push or pull request by any route.
2. **Mentions (step 1, X2c-B1).** With every `'`, `"` and `\` removed, a run of word characters
   mentions git when its last `/`-part is `git`, starts `git-`, or is `gh`, `hub` or `glab`. No
   mention: the guard says nothing and 2b's path continues.
3. **Plain (step 2; B1, R2-1, R3-1, R4-2).** With a mention anywhere in the command, it is unsure
   unless every mention is the command word of a simple command at top level or in a `( … )`
   subshell (not in `$( )`, backticks, process substitution, braces, quotes, a here-document, or as an
   argument of `env`, `xargs`, `sh -c`, `timeout`, `sudo`, `find -exec` and the like), spelled
   literally `git` (not a path, not a dashed form), and none of these appears anywhere in it: an
   assignment, leading or alone; `export`, `declare`, `typeset`, `readonly`, `local`, `unset`,
   `source`, `.`, `hash`, `alias`, `enable`, `builtin`, `command`, `shopt`, `eval`, `exec`,
   `function`, a `name()` definition; `cd`, `pushd`, `popd`; a word with a path part `.git`,
   `.gitattributes` or `.gitmodules` (any case; `.gitignore` and `.github` are fine). A command word
   holding `$`, a backtick, `*`, `?`, `[` or `{` is unsure.
4. **Global options.** Only the inert ones are plain: `--no-pager`, `-P`, `--no-replace-objects`,
   `--literal-pathspecs`, `--glob-pathspecs`, `--noglob-pathspecs`, `--icase-pathspecs`,
   `--no-optional-locks`. `-C`, `--git-dir`, `--work-tree`, `--namespace`, `--super-prefix`,
   `--exec-path`, `--config-env`, `-c` and `--bare` make it unsure; their value is skipped so a
   publishing subcommand behind them is still `git_publish`.
5. **Subcommands: a positive list (X2c-B2 as replaced by B2, R2-2).** Only listed read-mostly
   built-ins go on to the thread's rules and the user; `branch`, `reflog` and `remote` in their
   listing forms only; each listed subcommand only with options on its known-safe list (excluded,
   for example: `checkout -b/-B/-p`, `switch -c/-C`, `add -p/-e/-i`, `restore -p`, `hash-object -w`;
   unsure everywhere: `--ext-diff`, `--textconv`, `--filters`, `--exec`, `--output`, `grep -O`,
   `--show-signature`, anything unrecognised, an expanding argument before `--`). `config`, `reset`,
   `symbolic-ref`, `init`, `help`, `sparse-checkout`, `verify-commit`, `verify-tag` are not listed.
   An unlisted subcommand, including an alias, is unsure. A test checks the list against the
   installed git.
6. **Refused set (step 3, D-24, X2c-B1, X2c-B2), `fixed:git_publish`.** `gh`, `hub` and `glab` with
   any arguments; git's `commit`, `commit-tree`, `merge`, `pull`, `push`, `rebase`, `cherry-pick`,
   `revert`, `am`, `stash`, `send-email`, `request-pull`, `subtree`, `filter-branch`, `filter-repo`,
   `replace`, `notes`, `update-ref`, `tag`, and the plumbing and bridges that commit or push by
   another name (`send-pack`, `http-push`, `fast-import`, `replay`, `imap-send`, `quiltimport`,
   `archimport`, `cvsimport`, `cvsexportcommit`, `svn`, `p4`).
7. **Messages (Core's `PermissionMessages`).** `git_publish`: "Saffron never lets an agent commit,
   push or open a pull request. Leave your changes in the folder; the user publishes them."
   `git_unsure`: "Saffron could not tell what this command does with git, so it did not run. Run git
   on its own as `git <subcommand> …`, with nothing around it." The turn continues.
8. **What the guard guarantees, and what it does not.** It guarantees that a command it lets through
   names git only as a plain listed command whose program, configuration and repository the command
   itself does not change. It does not see a command that reaches git without naming it (a script,
   `make publish`, `npm run release`, a variable set in an earlier call), the CLI's starting
   environment, or earlier commands in the session (V2c-19). Those are held by layers 3 and 4 and the
   git pin, while the sandbox holds and commands have no network; a slice that gives commands network
   must exclude the forge and revisit R-003.

## Rationale

Every list of dangerous forms in 2b and 2c leaked under review, each time by a spelling that changed
which program runs, what it reads, or which repository it reads. A positive list inverts the burden:
the guard needs to know only the forms it lets through, and a form nobody thought of is refused. The
cost is false refusals, which tell the agent what to do instead, against a guarantee that holds
without the guard: the sandbox makes the repository read-only and gives commands no network.

## Consequences

- **Positive:** AC-5 holds as read in feature 0004 section 12 (`GitGuardTests`, built from section
  6.3 and every review round's rows, each enforcing line mutated and seen red); a refused attempt is
  recorded with no card to dismiss.
- **Negative / trade-offs:** `git -C sub log`, `cd sub && git status`, `grep -rn "git push"` and
  `GIT_PAGER=cat git log` are refused; agents must run git plainly from the working folder.
- **Risks:** R-003 (treated as above; residual: a route that does not name git, held by the sandbox
  while it holds; M-C3 and the sandbox layers owed after Y-1). R-034's V2c-19.

## Related Decisions

- [0025](0025-slice-2b-permissions-and-approval.md) (amended),
  [0012](0012-git-snapshots-and-publish.md) (refined),
  [0026](0026-exception-r-030-exact-always-allow.md),
  [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md),
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md)

## Amendment 1 (accepted on record, 2026-12-23): `[ … ]` and `{ …; }` are read

Issue #35. Point 3's rule on command words also refused any command with a `[ … ]` test or a `{ …; }` group, with no git in it, the
owner's own check among them. Now:

1. **`[` is an ordinary command word, and a group is the commands inside it**, each looked at as any other. A group must open where
   bash reads a command and be closed; `{g,}it`, `[[ … ]]` and an unclosed group are unsure, as before.
2. **With a mention of git, nothing is let through that was not.** Such a command beside a test or in a group stays refused, even
   `{ git status; }`. Only the words change: one that commits or publishes in a group is now `git_publish`.
3. **With no mention, everything in the command must be read for certain**, or it is unsure. The brace or bracket used to refuse these
   by accident, and what the guard does not look at elsewhere must not get through with it: a command that is not on a short list of
   those that run no argument may expand nothing (`env "$G" push`); a shell may only run a script by its name; `eval`, `source`,
   `alias`, `trap`, `xargs`, `case` and the like, functions, here-documents, arithmetic, and quoting this reader may end elsewhere than
   bash does are unsure. So `[ -f x ] && npm test -- "$name"` is still refused, wrongly but safely.
4. **A command with neither form is read exactly as before**, with its known limits (point 8): `env $G push` alone still says nothing.
   So does a script the command itself wrote (`echo … > x.sh; bash x.sh`), beside a test or not.

The allowance for reading and builds ([0072](0072-allow-reading-and-builds-for-a-thread.md)) has a reader of its own, which refuses both
forms; it is unchanged, so such a command is still asked about each time.

Checked by `GitGuardTests`, which also puts every command it refuses beside a test and in a group, and once by comparing the old and new
guard on 1.9 million random commands: none with a mention of git was let through, and about 9,000 of those newly let through, run in
bash with a stand-in `git`, never reached it.
