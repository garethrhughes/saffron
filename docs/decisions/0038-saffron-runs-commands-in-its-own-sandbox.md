# 0038 — Saffron runs every agent command in its own sandbox

**Date:** 2026-12-03
**Status:** Accepted. The design is [proposal 0002](../proposals/0002-saffron-owned-command-sandbox.md),
accepted on 2026-12-03 and built as slice 2e. On Linux it uses bwrap and libseccomp, as Flatpak does.
macOS and Windows are paused, and the Flatpak target is dropped
([0039](0039-drop-the-flatpak-target.md)).
**Decided by:** Gareth Hughes, 2026-12-03: "yes I think a saffron sandbox is the best way forward
here", after spike S10.
**Amends:** [0006](0006-provider-interface-claude-code-cli-first.md) (commands are no longer the
provider's to run), [0023](0023-slice-2b-spawn-contract.md) (the CLI's sandbox and Bash), in
direction only; the points that change are listed in proposal 0002 section 6 and will be written up
when it is approved.
**Amended by:** [0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md) (2026-12-08, owner: folders the user
lists from the home folder are bound read-only; a deny list can never be)
**Evidence:** [spike S10](../../spikes/s10-command-sandbox/RESULT.md)
**Risks:** R-054 raised; Y-1, R-029, R-031 and R-014 to narrow once built

## Context

The Claude Code CLI's sandbox can't start any command on default Ubuntu 23.10 and later (Y-1). AppArmor
refuses the capability its `apply-seccomp` helper needs in a nested user namespace. The fixes need root.
Other providers bring no sandbox (the SDK loop, Bedrock) or their own (another CLI).

## Options Considered

- **A. Keep the CLI's sandbox.** Breaks on most Linux desktops; one provider only.
- **B. Saffron runs commands itself, in its own sandbox, through one tool for every provider.** S10:
  bwrap with Saffron's own seccomp filter passes 25 of 25 probes on default Ubuntu with no root.
  Claude uses a bridge `run` tool as well as Bash.
- **C. An AppArmor profile shipped in the packages.** Attaches to a user-writable binary; not in the
  AppImage.

## Decision

> Saffron runs every agent command itself, in a sandbox it builds, through one `run` tool that every
> provider gets. The Claude Code CLI's Bash tool is turned off, and the CLI's own sandbox is no
> longer relied on.

## Rationale

It's the only option that works on default Ubuntu without root, and the only one that gives every
provider the same policy. Owning the process also brings live output, a reliable kill through the pid
namespace, and a private `/tmp`.

## Consequences

- **Positive:** commands work on default Ubuntu. One policy serves every provider. It closes, or is
  expected to close, Y-1, most of R-029 on Linux, R-031's shared `/tmp`, R-014 and V2c-19.
- **Negative:** Saffron owns security-critical code (R-054). bwrap becomes a Linux dependency. macOS
  is weaker (no pid namespace). Windows has no commands. Slice 2b and 2c contract code is reworked.
- **Owed:** the checks C-1 and C-3 to C-7 before or during slice 2e, and C-2 when macOS resumes. P-4,
  P-5, P-6 and P-8 were taken as recommended, pending the owner's confirmation.

## Related Decisions

[0006](0006-provider-interface-claude-code-cli-first.md), [0008](0008-process-boundaries.md),
[0023](0023-slice-2b-spawn-contract.md), [0025](0025-slice-2b-permissions-and-approval.md),
[0029](0029-slice-2c-spawn-contract-and-isolation-canary.md),
[0030](0030-git-guard-refuses-commit-and-publish.md)
