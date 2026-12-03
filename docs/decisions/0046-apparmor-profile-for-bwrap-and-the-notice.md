# 0046 — Ubuntu 24.04: an AppArmor profile for bwrap in the .deb, and a one-time notice

**Date:** 2026-12-03
**Status:** Accepted on record (ADR 0042): option (b) and the system change for the `.deb` are the owner's
([review of 2026-12-03](owner-review-2026-12-03.md), item 12, R-056); this records how they are built
**Decided by:** Claude (developer agent)
**Amends:** proposal 0002's "no root and no AppArmor change", for the `.deb` only;
[0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md) (what the user is told when the self-test reports
`user_namespaces_off`)

## Decision

1. **The profile** is `packaging/linux/apparmor/saffron-bwrap`: Ubuntu 24.10's `bwrap-userns-restrict` written for
   24.04's AppArmor 4.0 (`abi <abi/4.0>`). It is the narrow form: `/usr/bin/bwrap` may use the user namespace, and
   every program it starts is stacked with `unpriv_bwrap`, which has no capabilities. It uses Ubuntu's profile names
   (`bwrap`, `unpriv_bwrap`), so a system upgraded to 24.10 has one definition, not two claiming `/usr/bin/bwrap`.
   `Saffron.Platform.Linux` copies it beside the app as `apparmor/saffron-bwrap`.
2. **The `.deb`** (`packaging/linux/deb/postinst` and `postrm`, added to the GTK4 backend's package by
   `packaging/linux/Saffron.Deb.targets`; see `packaging/linux/README.md`):
   - postinst `configure` installs it as `/etc/apparmor.d/<package>-bwrap` and loads it only when AppArmor is on,
     `kernel.apparmor_restrict_unprivileged_userns` is 1, and no other file in `/etc/apparmor.d` names
     `/usr/bin/bwrap`. If another such file appears later (an upgrade to 24.10), Saffron's is removed at the next
     configure and the other reloaded. A file of that name without Saffron's marker line is left alone. A profile that
     fails to load is removed; the install never fails.
   - postrm `remove` and `purge` unload and remove Saffron's file (only if it carries the marker), and reload another
     bwrap profile if one exists.
3. **The notice.** When the sandbox reports `user_namespaces_off` and the head reads the restriction as 1, the engine
   raises a `MachineNotice` once, and the window shows it in its dialog (frame Dialogs, wide form): "Agents can't run
   commands on this computer", the cause, the two commands that install the profile shipped beside the app (in mono,
   the path shell-quoted, with **Copy commands**), or upgrading to Ubuntu 24.10 or later; the file tools still work. A
   build without the profile beside it names the `.deb` and the upgrade only. Closing it, by either button, dismisses
   it for good (setting `notice.user_namespaces_restricted.dismissed`); one raised but not dismissed comes back after a
   restart at the next refusal. The agent's refusal text is unchanged. Log events 1076 and 1077 carry the kind only.
4. **Why a dialog.** The design has no place for a machine setting: the Providers page is about accounts and tools,
   and a thread's refused-command row belongs to that thread and is the agent's. The dialog is seen once whichever
   screen is open, and already has the wide form and mono runs for commands. A design gap for the designer.

## Proven and not proven

- Proven: the profile parses with Ubuntu 24.04's `apparmor_parser` 4.0.1 (`-Q -K -T`, in an `ubuntu:24.04`
  container). postinst and postrm run in that container with a stubbed parser through: a fresh install, a reinstall,
  a system profile appearing, a fresh install beside one, remove, purge, a foreign file of the same name, and a real
  parser that cannot load inside a container (the file is removed, exit 0).
- Not proven: the profile loaded into a 24.04 kernel and bwrap then running Saffron's sandbox (needs a 24.04 machine
  or VM with root); a `.deb` built by `CreateDeb` with the scripts in it (no release build yet); the notice drawn in
  the GTK window.
