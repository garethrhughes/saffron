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
lists from the home folder are bound read-only; a deny list can never be) · this record's own
[Amended 2026-12-10](#amended-2026-12-10) section (the sandbox hardening of 2026-12-09 and 2026-12-10, accepted on record)
**Evidence:** [spike S10](../../spikes/s10-command-sandbox/RESULT.md)
**Risks:** R-054 raised; Y-1, R-029, R-031 and R-014 to narrow once built. 2026-12-10: R-054 narrowed, R-065's
mitigations grown, R-066 raised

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

## Amended 2026-12-10

The decision stands. The sandbox it built was hardened on 2026-12-09 and 2026-12-10 (commits 1d28f99, 7204efc, ad7617c,
ece1b98, 2388c7e); each change is stricter than before and is accepted on record
([ADR 0042](0042-what-comes-to-the-owner.md)). The policy points are in
[ADR 0040's Amended 2026-12-10](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md#amended-2026-12-10) and
[feature 0006, section 3](../features/0006-slice-2e-command-sandbox.md#3-design-as-built); in short:

- The rest of a work tree around a subfolder project is not shown when it is, holds or sits inside a folder the sandbox
  never shows (the deny list, Saffron's own folder in home, the provider runtimes' folders), is or holds a hidden folder
  or Saffron's data folder (a worktree inside the data folder is still shown), or is or sits inside a masked folder. A
  command whose work tree is not shown has no repository.
- The deny list and masks are laid over every folder a command is shown, and over the resolved target of a denied or
  masked entry outside the hidden folders, with or without toolchain folders listed.
- Masks are mounted last but for the policy's own files; folders between the working folder and a mask inside it are
  pinned so they cannot be renamed or removed; a denied or masked path reached through a link below the working folder
  refuses the command; the self-test checks each mask.

Risks: R-054 narrowed (an entry linked out of home is no longer readable through the read-only root), R-065's
mitigations grown, R-066 raised (a home or denied folder kept as a git repository).

## Amended 2026-12-30

An agent's own command without the network no longer starts with an empty `/tmp`: the thread's agents share one, a folder in Saffron's data folder ([0091](0091-a-threads-tmp-is-kept-and-plain-git-may-stand-in-a-list.md), points 1 to 4, owner, security exception; [feature 0054](../features/0054-fewer-wasted-commands.md), section 4). It is still never the computer's own. Every other command's stays private and empty.

## Related Decisions

[0006](0006-provider-interface-claude-code-cli-first.md), [0008](0008-process-boundaries.md),
[0023](0023-slice-2b-spawn-contract.md), [0025](0025-slice-2b-permissions-and-approval.md),
[0029](0029-slice-2c-spawn-contract-and-isolation-canary.md),
[0030](0030-git-guard-refuses-commit-and-publish.md)
