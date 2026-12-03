# 0044 — Build channel: dev and installed builds side by side

**Date:** 2026-12-03
**Status:** Accepted on record (ADR 0042)
**Decided by:** Claude (developer agent), under [ADR 0042](0042-what-comes-to-the-owner.md), as the follow-up the owner
asked for in the [review of 2026-12-03](owner-review-2026-12-03.md)
**Amends:** [0005](0005-app-data-sqlite-and-saffron-files.md) (the folder names), [0027](0027-projects-and-worktrees.md)
(the worktree lock reason and branch prefix)

## Context

A dev build and an installed build shared every per-install name: the data folder, `~/.saffron`, the keychain
service, the GTK application id (so one refused to start while the other ran), the runtime socket folder, and the lock
reason and branch prefix of worktrees. Clean-up in one could treat the other's worktrees as its own.

## Decision

1. **One channel per build.** `SaffronChannel` in `Directory.Build.props`: `saffron` for Release, `saffron-dev` for
   every other configuration, overridable with `-p:SaffronChannel=` (`saffron` or `saffron-<lowercase word>`; anything
   else fails the build). `Saffron.Contracts` compiles it into `Saffron.Contracts.Hosting.AppIdentity` as constants
   (AOT-safe: no reflection, no configuration file).
2. **Every per-install name comes from `AppIdentity`.**

   | Name | `saffron` | `saffron-dev` |
   |---|---|---|
   | Data folder (Linux `~/.local/share/<x>`) | `saffron` | `saffron-dev` |
   | Global definitions folder | `~/.saffron` | `~/.saffron-dev` |
   | libsecret service | `saffron` | `saffron-dev` |
   | GTK application id, single-instance lock, desktop entry | `dev.saffron.app` | `dev.saffron.app.dev` |
   | Runtime socket folder | `$XDG_RUNTIME_DIR/saffron` | `$XDG_RUNTIME_DIR/saffron-dev` |
   | Worktree lock reason, branch prefix | `saffron`, `saffron/` | `saffron-dev`, `saffron-dev/` |
   | Window and notification title | Saffron | Saffron Dev |
   | `.deb` package name | `saffron` | `saffron-dev` |

   A project's own `.saffron/` folder is the same on every channel: it belongs to the project, not the install. The
   snapshot store's internal branch stays `saffron`: it lives in the thread's own store, never in a user's repository
   ([0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md)). The icon file name stays `dev.saffron.app`.
3. **Clean-up touches only its own channel.** It already works from the channel's own database and data folder, not
   from `git worktree list`; with the lock reason and prefix per channel, a worktree of the other channel is neither
   recorded nor matched.
4. **The dev desktop entry** (`scripts/dev/install-desktop-entry.sh`) is `dev.saffron.app.dev`, "Saffron Dev", and
   refuses a head built without the dev id. The uninstall script removes both it and an older `dev.saffron.app`
   entry. Fixtures keep their own `saffron-fixtures` data folder, with the channel inside it.

## The data dev builds already wrote

Dev builds before this wrote `~/.local/share/saffron`, `~/.saffron` and the keychain service `saffron`. Nothing moves
them. From now on a dev build starts empty in `saffron-dev`, and the first installed build finds the old folders as its
own: the owner's dev threads, settings and keychain entries.

**Recommendation: offer no one-time move.** Only the owner has such folders (nothing has been released), so a
migration would be code that runs once on one machine and then for no one. To keep the dev history with dev builds,
rename the folders before installing a release (`mv ~/.local/share/saffron ~/.local/share/saffron-dev`, likewise
`~/.saffron` to `~/.saffron-dev`; the token is entered again in Providers); or leave them to the installed build.
Nothing was built.

## Consequences

- Tests check every name per channel (`AppIdentityTests` for `saffron`, `saffron-dev` and `saffron-beta`); the suite
  passes with `-p:SaffronChannel=saffron` too.
- A third channel (a beta) is a build flag, not a code change.
