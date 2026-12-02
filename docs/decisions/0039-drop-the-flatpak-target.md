# 0039 — The Flatpak target is dropped

**Date:** 2026-12-03
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-12-03: "also happy to drop flatpak" (proposal 0002, P-3)
**Amends:** [0009](0009-packaging-and-updates.md): Linux releases are AppImage and `.deb` only

## Context

[0038](0038-saffron-runs-commands-in-its-own-sandbox.md) has Saffron run agent commands in bwrap.
Inside a Flatpak, bwrap cannot create the namespaces it needs, so a Flatpak build could not run
commands without `flatpak-spawn --sandbox`, which has not been checked.

## Decision

> Saffron is not built or released as a Flatpak. Linux releases are AppImage and `.deb`.

## Consequences

- **Positive:** one less packaging target, and no second sandbox route to build and check.
- **Negative:** no Flathub listing. Users of Flatpak-only distributions use the AppImage.
