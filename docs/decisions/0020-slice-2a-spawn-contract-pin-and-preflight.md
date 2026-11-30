# 0020 — Slice 2a: the CLI spawn contract, the pinned binary and the preflight

**Date:** 2026-12-01
**Status:** Partly accepted. Points 2 and 6 are Gareth Hughes's, 2026-11-30: O-1 "Don't offer
Bash", O-2 "Block with override" (feature 0002). Every other point was taken by the architect or
the developer agent while designing and building slice 2a (D-2 to D-7, D-14, D-16, X-1 to X-4) and
is **Proposed, pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes for O-1 and O-2 (quoted above); the rest pending review.
**Amends / Supersedes:** amends [0006](0006-provider-interface-claude-code-cli-first.md): its S3
amendment's spawn contract ("`--permission-prompt-tool`, and `--settings` carrying an `ask` rule
for every granted tool") is replaced, for slice 2a only, by the interim contract below, and its
slice 1 amendment point 3 ("preventing it needs a start with no message, checked first") is met by
the preflight.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (the pinned CLI identity and the
preflight folders are new rows there) · **Risks:** R-014, R-020 and R-021 treated (pending the
owner); R-023 and R-024 raised, Open
**Proposal:** none; feature [0002](../features/0002-slice-2a-tools.md) sections 2 and 3, under
[0019](0019-slice-2-in-four-parts.md)

## Context

Slice 2a turns the CLI's built-in file tools on in Scratchpad threads before 2b brings
`saffron-bridge` and permission prompts, so 0006's contract, which routes every call through a
permission-prompt tool and `ask` rules, cannot be used yet. The slice 1 security review made two
conditions of slice 2: pin the `claude` binary instead of searching PATH at every spawn (R-020),
and block untested CLI versions with a check that hands the CLI no user message (R-021). The
checks V-1 to V-14 (feature 0002 §9.1, CLI 2.1.332, Linux) showed four places where the design
did not survive contact with the CLI.

## Options Considered

### Option A — An interim fixed-policy contract, with the bridge contract back in 2b
- **Summary:** the CLI's own flags fence the five file tools to the thread's folder; Saffron
  checks `init` and every call, and kills the turn on an out-of-policy success.
- **Pros:** file tools in 2a without the hub; each layer is documented and was checked (V-2 to V-5).
- **Cons:** until 2b the CLI is the only fence, and a change in it shows only after the fact.

### Option B — Wait for 2b's bridge before any tool runs
- **Summary:** keep 0006's contract and build 2a and 2b together.
- **Pros:** one contract, no interim.
- **Cons:** undoes [0019](0019-slice-2-in-four-parts.md)'s split, which the owner chose.

### Option C — `--permission-mode dontAsk` (the design as written)
- **Summary:** the mode the design chose, reported in `init`.
- **Cons:** V-2: with `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1` the CLI forces any mode but `default`
  back to `default`, and the scrub is not given up (R-014). Not buildable.

## Decision

> Slice 2a runs the CLI under an interim contract with no bridge and no permission prompts,
> starts only a pinned and preflighted binary, and blocks untested versions with a per-pin
> override. 2b replaces the interim contract with 0006's bridge contract.

1. **Arguments** (`SpawnContract.Arguments`, `SpawnContract.Version` = 2):
   `-p --verbose --input-format stream-json --output-format stream-json --include-partial-messages
   --setting-sources "" --strict-mcp-config --disable-slash-commands
   --tools "Read,Grep,Glob,Edit,Write" --permission-prompts none --settings <policy>
   --model <alias>` and `--session-id` or `--resume`. The policy, passed inline and compared byte
   for byte by a test: allow `Edit(*)`, `Write(*)`; deny `Bash`, `WebFetch`, `WebSearch`,
   `NotebookEdit`, `Agent`, `Task`, `Skill`; `blockReadsOutsideWorkingDirectories` and
   `blockWritesOutsideWorkingDirectories` true; `disableAllHooks` true. The environment is slice
   1's, unchanged. A turn grants exactly those five tools or none; anything else throws before a
   process starts.
2. **Bash is not offered in 2a** (owner, O-1 b). No `ask` rules and no
   `--permission-prompt-tool`, `--mcp-config` or git deny rules until 2b and 2c.
3. **No `--permission-mode`** (departure X-1). The CLI forces `dontAsk` back to `default` while
   the scrub is on (V-2), so the build passes `--permission-prompts none`, which denies anything
   that would have prompted, and the `init` check expects `permissionMode` = `default`. The `init`
   check also requires `tools` to be exactly the granted set (D-4); slice 1's checks stay.
4. **Saffron checks every call too** (D-3). A call naming an ungranted tool or a path outside the
   folder is `Denied` when the CLI refused it; a result is also `Denied` when its
   `permission_decision.decision` is `reject` or `deny` (X-2, V-4 saw only `reject`). An
   out-of-policy call that succeeded kills the tree and ends the turn `policy_breach`, not
   retryable.
5. **The binary is pinned** (R-020; D-5, D-6, D-16, X-4). Resolved from the captured PATH once at
   the first start with no pin, and afterwards only when the user presses **Check again**. Stored
   in `provider.claude.runtime`: found path, resolved target, device, inode, size, modified time
   and version. Every file and folder in the link chain must be owned by the user or root and not
   other-writable; group write is accepted only for the user's private group (X-4: the installer
   leaves `versions/` 0775). The target must be a native executable (no script). At every start
   and immediately before every spawn the chain is re-read and compared with the pin; any
   difference blocks with `runtime_changed` and no process starts. File identity is read through
   `IFileIdentityReader` (`statx` on Linux; Windows and macOS fail closed until slice 9).
   `ProbeRuntimeAsync` is replaced by `ResolveRuntimeAsync`, `CheckRuntime` and `PreflightAsync`
   (D-14).
6. **Untested versions are blocked, with an override** (owner, O-2 b). A version not in
   `TestedVersions` blocks the composer. The Providers card offers **Use this version anyway**;
   it is allowed for that pin only, only after the preflight passes, and any change to the pin
   clears it. Adding a version to `TestedVersions` is a code change with M-A1 to M-A5 rerun.
7. **The no-token preflight** (R-021; D-7, X-3). Once per pin and `SpawnContract.Version`, before
   the first real turn: the turn's exact contract with no token variable, fresh 0700 config and
   work folders (deleted afterwards) and the fixed text `Saffron preflight`. It fails closed on any
   `init` mismatch, a version other than the pin's, any model output other than the CLI's own
   synthetic not-logged-in line, a result without `is_error`, a timeout (30 s), files in the work
   folder other than the CLI's known empty placeholders, or managed settings on the machine. A
   failed or missing preflight blocks with `RuntimeNotTrusted`; no user message reaches the binary.
8. **2b brings back 0006's bridge contract** (`--mcp-config` with `saffron-bridge`,
   `--permission-prompt-tool`, `ask` rules), and with it a content hash of the binary at resolve
   and at start before Bash is enabled (R-024), and a process group on Unix and a job object on
   Windows for the CLI's tree (D-12; 2a bounds the standard-error wait after a kill instead).

## Rationale

Option A is the only one that keeps 0019's order and the scrub that keeps the token from agent
commands. Not offering Bash makes "no agent command can run" structural rather than one CLI
behaviour away (the owner's O-1). A pinned, preflighted binary turns R-020 and R-021 from an
unchecked PATH search into a refusal before any user data reaches an unknown program, and the
per-pin override lets the owner keep working the day the CLI updates itself (the owner's O-2).

## Consequences

- **Positive:** an agent reads and edits files in its own folder; a changed or unknown binary is
  refused before it is started with the user's message; every contract break `init` can show is
  caught by the preflight.
- **Negative / trade-offs:** the composer blocks after every CLI self-update until Check again,
  and, for an untested version, the override; the interim contract is replaced in 2b; group write
  by the user's private group is trusted.
- **Risks:** R-023 (Open): until 2b the CLI's own permission handling is the only fence; the
  tripwire sees a breach only after the tool ran; if one is seen, that version leaves
  `TestedVersions`. R-024 (Open): a swap between check and start, or an in-place rewrite keeping
  size and mtime, is not seen; 2a gives agents no write outside their folder. The preflight cannot
  exercise the tool policy without a token; that rests on the `init` check, the tripwire and M-A5
  per version. Server-managed settings and `--managed-settings` are not files the preflight can see.

## Related Decisions

- [0006](0006-provider-interface-claude-code-cli-first.md) (amended),
  [0007](0007-secrets-keychain-store.md), [0008](0008-process-boundaries.md),
  [0019](0019-slice-2-in-four-parts.md), [0021](0021-slice-2a-tool-calls-failure-and-retry.md)
