# Queued design files

The designer's newer versions of files that already exist and that the app is built from or measured against. They wait here, unchanged,
until their round of [feature 0047](../../features/0047-the-2026-12-27-design-answers.md) is built: in their own place they would break
`check-geometry.sh` (a screen's reference) before the app has caught up. New frames and the deltas are already in `docs/design/`.

The round's first commit moves its files to the same path under `docs/design/` and deletes its folder here.

Rounds B, C and F have moved theirs, and rounds D, E and G have none here.

| Folder | Files | Why they wait |
|---|---|---|
| `round-h/` | `WsTerminal`, `RunView` | Their references change: the drawer's controls are 24 high and its foot has no "shell: fish" (DQ-451, DQ-455); "skipped, branch not taken" (DQ-480). The app draws these already |
