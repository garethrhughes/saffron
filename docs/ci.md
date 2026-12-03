# CI and local checks

`.github/workflows/ci.yml` runs on pull requests and on pushes to `main`. It was written on
2026-11-30 on a Linux machine with no CI to run it on. **It has not run yet.** The Linux job's
steps were each run by hand on that machine; the Windows and macOS job was not, and could not be.

## Jobs

| Job | Runner | What it does |
|---|---|---|
| Linux | `ubuntu-24.04` | Locked restore, build (warnings are errors), tests, `dotnet format --verify-no-changes`, generated tokens unchanged, the privacy guard, vulnerable-package list, then the GTK4 head launched under Xvfb and its element boxes compared with `docs/design/reference/Main.geometry.json` |
| Windows, macOS | `windows-2025`, `macos-15` | Installs the MAUI workload, locked restore, build and tests of `Saffron.Desktop.slnf` (everything but the GTK4 projects), which includes the `Saffron.App` head |
| Semgrep | `ubuntu-24.04` | `p/owasp-top-ten`, `p/secrets`, `p/csharp`, `p/github-actions`; an ERROR finding fails the job |

## The same checks locally (Linux)

```bash
R=/path/to/saffron
dotnet restore $R/Saffron.slnx --locked-mode
dotnet build   $R/Saffron.slnx --no-restore
dotnet test    --solution $R/Saffron.slnx --no-build
dotnet format  $R/Saffron.slnx --verify-no-changes --no-restore
node --test    $R/scripts/__tests__/privacy-screening.test.mjs
$R/scripts/fidelity/check-geometry.sh $R/out/fidelity/$(date +%s)        # Xvfb; shows nothing on the desktop
$R/scripts/fidelity/check-slice1.sh   $R/out/slice1/$(date +%s)          # input, AT-SPI, frame time, 2x captures; local only
$R/scripts/fidelity/check-engine.sh   $R/out/engine/$(date +%s)          # the app on the real engine, end to end; local only
$R/scripts/fidelity/window-frame/check.sh $R/out/window-frame/$(date +%s) # nested headless KWin; local only
```

To see the app's icon in the desktop's launcher and task manager for a build run from `bin/`:
`scripts/dev/install-desktop-entry.sh` (and `uninstall-desktop-entry.sh` to take it away). Both write only
under `$XDG_DATA_HOME` (default `~/.local/share`). After changing the designer's icon, run
`python3 scripts/assets/generate-linux-icons.py` and commit what it writes.

`dotnet test` uses Microsoft.Testing.Platform (`global.json`), so it takes `--solution` or
`--project`, not a bare path. The test platform's telemetry extension is removed from every
test project in `Directory.Build.targets`.

On Linux `Saffron.App` (the Windows and Mac Catalyst head) is inert: it compiles nothing and
prints that it was not built.

## Lockfiles

Every project has a committed `packages.lock.json`, and restore runs with `--locked-mode`.
`Saffron.App` is the exception until its files exist: it restores a different target framework on
each OS, so it has `packages.windows.lock.json` and `packages.maccatalyst.lock.json`, and neither
could be generated on Linux. Until one is committed, that project restores **unlocked** on that OS;
the job warns and uploads the generated file as an artifact. Commit both files from the first
green run, and the restore is locked from then on with no workflow change.

## Assumptions that could not be verified

Each of these is a guess until the first run. Fix the workflow, not the claim.

1. `actions/setup-dotnet` can install the SDK `global.json` pins (11.0.100, `rollForward: latestPatch`) on all three runner images.
2. `dotnet workload install maui-windows` and `maui-maccatalyst` work for .NET 11 on `windows-2025` and `macos-15`, and the Xcode that image selects by default is one the Mac Catalyst workload accepts.
3. The MAUI workload accepts `Microsoft.Maui.Controls` 11.0.10 (the version pinned in `Directory.Packages.props` for the shared UI library) beside its own packs. If it insists on its own version, set `MauiVersion` to match.
4. `Saffron.App` builds at all: its project file, `Platforms/Windows/*`, `Platforms/MacCatalyst/*` and the placeholder icon were written from the MAUI template's shape without a build. In particular: no `Package.appxmanifest` is included (the app is unpackaged), `UIDeviceFamily` is 6 (the Mac idiom), and warnings are errors.
5. `TreatAsLocalProperty="RestoreLockedMode"` lets `Saffron.App` turn locked mode off for itself while `--locked-mode` is on the command line.
6. A class library that references `Microsoft.Maui.Controls` as a plain `net11.0` package (no `UseMaui`) is usable from a `net11.0-windows` / `net11.0-maccatalyst` MAUI app. This is how the GTK4 head consumes it, and it is unverified for the other two.
7. On Ubuntu 24.04, `libgtk-4-1` (GTK 4.14), `libwebkitgtk-6.0-4`, `xvfb`, `xauth`, `dbus-daemon`, `x11-apps` (for `xwd`) and `ffmpeg` are the right package names and are enough for the head to start under Xvfb. The head was only ever run against GTK 4.22 and Pango 1.57. The backend package references WebKitGTK bindings; whether the native library must be present was not tested.
8. Geist renders with the same metrics there: the geometry check depends on text only for the status pill and the command field's position, both within 0.5 px locally (the tolerance is 1 px).
9. `pipx` is present on `ubuntu-24.04` and Semgrep 1.164.0 installs with it.
10. `dotnet list package --vulnerable` keeps the sentence the job greps for.
11. The action commits pinned in the workflow are the tags named beside them (read with `git ls-remote` on 2026-11-30).
12. Line endings: `.editorconfig` asks for LF and there is no `.gitattributes`. If a Windows checkout converts to CRLF, the generated-token test and `dotnet format` may fail there; add `* text=auto eol=lf` then.

## Machine prerequisites (Linux)

- Native AOT (the `saffron-bridge` executable, slice 2b) needs clang (or gcc) and zlib headers (`clang zlib1g-dev` on
  Ubuntu; the CI job installs them). Every build of the Linux head and of `tests/Saffron.Bridge.Tests` publishes the
  bridge (`src/Saffron.Bridge/Saffron.Bridge.Publish.targets`), so `dotnet build` fails without them.
- Commands run in Saffron's own sandbox ([0038](decisions/0038-saffron-runs-commands-in-its-own-sandbox.md),
  [0040](decisions/0040-the-run-tool-the-sandbox-policy-and-the-self-test.md), feature 0006): bubblewrap 0.5.0 or later at
  `/usr/bin/bwrap` and libseccomp 2.5 or later (`bubblewrap libseccomp2` on Ubuntu; the CI job installs them). No root
  and no AppArmor change: the distribution's own bwrap works under Ubuntu's user-namespace restriction. Without them
  `tests/Saffron.Sandbox.Tests` fails and the app refuses every command with the reason.

## Not in CI yet

- Launching the Windows and macOS heads (the plan asks for it from slice 1).
- The pixel-diff layer of the fidelity suite (ADR 0015). Element boxes and sampled colours are compared for
  WsNew, Main and Providers in three themes; the overlay against the reference renders is still reviewed by eye.
- `scripts/fidelity/check-slice1.sh`: synthetic input, the AT-SPI tree and the frame-time run need a window
  manager (`kwin_x11`), `at-spi2-core`, Python with `gi` and Pillow, none of which the CI image is known to have.
  Run locally and reported in the pull request.
- `scripts/fidelity/check-engine.sh`: the whole app on the real engine and a real database with a scripted
  provider and an in-memory secret store (first run, token, start, stream, pause, follow-up, relaunch, SIGTERM,
  SIGKILL, delete), then the real composition on a throwaway keyring. Same tools as above, plus
  `gnome-keyring-daemon` and `busctl`. Local only.
- A fixture (`--fidelity-fixture <name>`, Debug builds only) never opens the real data folder: its data and
  logs go to `saffron-fixtures/saffron` beside it, it runs under the application id `dev.saffron.app.fixture`,
  and the top bar says "FIXTURE <name>: not your real data". A Release build refuses the switch.
- One Saffron per session: a second launch brings the first one's window forward and exits 0
  (`check-engine.sh`, part `twice`).
- A box in `tests/fidelity/known-design-defects.tsv` is reported by `check-geometry.sh` as a known design
  defect and does not fail the job; every other miss does.
- The window-frame transparency check, which needs KWin.
- Publishing and releases (slice 9).

## Live checks and the nightly run (local, the owner's machine)

`scripts/fidelity/check-live.sh <empty dir>` runs the slice 2 manual checks live: the whole app (Debug build) on the
real engine, the installed Claude Code CLI on model haiku, Saffron's own sandbox and git, driven over AT-SPI in the
isolated session `run-headless.sh` starts. Three launches on one throwaway data folder (`scripts/fidelity/drive_live.py`
lists what each checks), then the logs, the throwaway repository and this repository are checked on disk. It writes
`<dir>/report.md`: each check with pass, fail or skipped and a line of evidence, screenshots of failures, the estimated
cost and the duration. Not in CI: it needs a logged-in CLI and spends a little of the owner's subscription.

- **The login.** The fixture (`--fidelity-fixture live`, banner "FIXTURE live: not your real data") passes the CLI's
  existing login folder (`SAFFRON_LIVE_CLI`, default `~/.claude`) to the CLI as its config folder, in place of a token.
  Nothing reads, copies or prints it; no keychain is read ([0043](decisions/0043-live-checks-and-the-nightly-run.md)).
- **Where it runs.** Everything is under `/var/tmp/saffron-live-<id>`, never in a repository (the CLI leaves
  placeholder files where it runs, feature 0004 Z-1; not `/tmp`, which the sandbox replaces). The root and the CLI's
  session folders for it (`<login>/projects/-var-tmp-saffron-live-<id>*`, matched by name, never read) are deleted
  afterwards; `KEEP=1` keeps the root.
- **The CLI version.** The binary is pinned for the run: the installed CLI updates itself, and a binary that changes
  under a pinned runtime is refused mid-run, as it should be. `SAFFRON_LIVE_VERSION=<v>` runs an installed version
  beside the current one. A version not in `TestedVersions` is allowed with "Use this version anyway" in the run's own
  data folder only.
- **The model.** Prompts are narrow ("Use the run tool once with exactly this command: ..."), the checks read outcomes
  (rows, events, files), and a scenario whose model did not make the asked-for call is tried once more, which the
  report says.
- **Needs:** what `check-slice1.sh` needs, plus the `claude` CLI logged in, `bubblewrap` and `libseccomp2`.

`scripts/dev/nightly.sh` clones `main` into `/var/tmp/saffron-nightly-<stamp>` (never a working tree anyone uses), runs
the local check set, `check-geometry.sh` and `check-live.sh` in the clone, and keeps the logs, the live report and its
screenshots in `~/.local/state/saffron-nightly/<stamp>/` (the newest 14). On a failure it opens, or updates, one issue
labelled `nightly` on `garethrhughes/saffron` with the gh CLI's own login; a pass closes it. The repository is public, so
the issue holds only the failed steps, the failed checks' ids and names, the commit and the CLI version: no path, user
name, command, task text, log line or file contents. `NIGHTLY_DRY_RUN=1` prints what it would send; `NIGHTLY_STEPS`
narrows the steps. `scripts/dev/install-nightly.sh` sets it up as a systemd user timer at 02:30 local time (a night the
machine is off is not made up); `scripts/dev/uninstall-nightly.sh` removes it.
