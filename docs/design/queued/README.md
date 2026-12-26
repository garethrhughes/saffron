# Queued design files

The designer's newer versions of files that already exist and that the app is built from or measured against. They wait here, unchanged,
until their round of [feature 0047](../../features/0047-the-2026-12-27-design-answers.md) is built: in their own place they would break the
build (`tokens.css`) or `check-geometry.sh` (a screen's reference) before the app has caught up. New frames and the deltas are already in `docs/design/`.

The round's first commit moves its files to the same path under `docs/design/` and deletes its folder here.

| Folder | Files | Why they wait |
|---|---|---|
| `round-b/` | `WsDone` | The strip, the switches and the button moved; `check-geometry.sh` compares the built screen with it |
| `round-c/` | `WsTerminal`, `tokens.css` | The same; and `tokens.css` now declares `term-danger`, which the generator derives and so refuses until it is taken out of `DerivedRoles.Inked` |
| `round-f/` | `WsAll`, `SettingsGeneral` | The footer's link and the Notifications group; `check-geometry.sh` compares the built screens with them |

`docs/design/README.md` and the deltas already describe these files as corrected.
