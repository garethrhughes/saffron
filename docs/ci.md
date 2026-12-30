# CI and local checks

`.github/workflows/ci.yml` runs on pull requests and on pushes to `main`. It was written on 2026-11-30 and has run on
every push to `main` since; until pull request #6 every run failed. Earlier versions of this page said it had never run:
that was wrong (corrections log, row 38). The failures, and what fixed each, are in that pull request: Semgrep (two
reads of the event table), the sandbox probes on Ubuntu 24.04 (below), a git test that met the runner's system
`safe.directory=*`, two tests that read state before it settled, and the fidelity check on GTK 4.14 (the theme's frame
around a window drawn without a compositor, fixed in the app; and text metrics, so that check now runs in an `ubuntu:26.04`
container).

**The Windows and macOS jobs are off.** Decided by Gareth Hughes, 2026-12-03: "Disable the mac and windows builds for
now"; Windows and macOS are paused (proposal 0002, P-1 and P-2). The job is kept in `ci.yml` with `if: false`; delete
that line to turn it back on. Where it had got to (runs 47001504936 and after): the bridge's runtime identifiers (fixed,
NU1004), CRLF on Windows (fixed, `.gitattributes`), Xcode 27.2 on the `xcode-27` image and Mac Catalyst 17.0 (set);
`Saffron.App` built on Windows; both of its lockfiles are committed. Not reached: a green Mac Catalyst build, and the
Windows test run on the test projects that hold on every OS (the engine's own tests are Linux-only until slice 9).
Known Windows gap to check when the job returns: an agent's `returns:` schema near its 64 KiB cap does not fit
Windows' 32,767-character command line; it fails as `arguments_too_long` (risk R-062).

## Jobs

| Job | Runner | What it does |
|---|---|---|
| Linux | `ubuntu-24.04` | The sandbox host's versions (information), locked restore, build (warnings are errors), the sandbox on stock 24.04 (must refuse commands as `user_namespaces_off`), an AppArmor profile for `/usr/bin/bwrap`, tests, `dotnet format --verify-no-changes`, Release build, generated tokens unchanged, the privacy guard, vulnerable-package list |
| Linux fidelity, one job for each of the three themes | `ubuntu-24.04`, in an `ubuntu:26.04` container (GTK 4.22, Pango 1.57) | Locked restore, build, the notifications of the real head on a private bus (`check-notifications.sh`; in the dark theme's job only), the tests on a real GTK label and window and on a shell's render nodes (`SelectableLabelTests`, `PaintedFramesWindowTests`, `FocusStaysWithWhatIsGoneTests` and `Terminal.TerminalPainterTests`, which the Linux job skips as it has no display; none may be skipped here), then the GTK4 head launched under Xvfb: element boxes within 1 px of `docs/design/reference/` and sampled colours equal to the roles, six frames in three themes; the captures are kept as the `fidelity-linux` artifact |
| Windows, macOS (**off**, see above) | `windows-2025`, `xcode-27` (Xcode 27.2 selected) | Installs the MAUI workload, locked restore, build of `Saffron.Desktop.slnf` (everything but the GTK4 projects), which includes the `Saffron.App` head, and the test projects that hold on every OS |
| Semgrep | `ubuntu-24.04` | `p/owasp-top-ten`, `p/secrets`, `p/csharp`, `p/github-actions`; an ERROR finding fails the job |

## The same checks locally (Linux)

The shell's tests (feature 0045) need `/usr/bin/bash` and `/usr/bin/fish`. Its drives (`check-shell.sh`, `check-shell-page.sh`, `check-shell-engine.sh`) and `check-logout.sh`, which runs a real KWin and ksmserver in a sandbox of its own, are local only.

```bash
R=/path/to/saffron
dotnet restore $R/Saffron.slnx --locked-mode
dotnet build   $R/Saffron.slnx --no-restore
dotnet test    --solution $R/Saffron.slnx --no-build
dotnet format  $R/Saffron.slnx --verify-no-changes --no-restore
node --test    $R/scripts/__tests__/privacy-screening.test.mjs
node --test    $R/scripts/__tests__/own-session.test.mjs  # a finished or stopped screen test leaves nothing running; Xvfb and private buses; also in CI
H=$(mktemp -d) && env -u DISPLAY -u WAYLAND_DISPLAY XDG_RUNTIME_DIR=$H dotnet test --solution $R/Saffron.slnx --no-build  # as CI: no display
GDK_BACKEND=x11 SAFFRON_PRIVATE_DISPLAY=1 xvfb-run --auto-servernum dotnet test --project $R/tests/Saffron.Platform.Linux.Tests --no-build --filter-class Saffron.Platform.Linux.Tests.SelectableLabelTests Saffron.Platform.Linux.Tests.PaintedFramesWindowTests Saffron.Platform.Linux.Tests.FocusStaysWithWhatIsGoneTests Saffron.Platform.Linux.Tests.SelectedLabelTests Saffron.Platform.Linux.Tests.TabFromAPressTests Saffron.Platform.Linux.Tests.PrimarySelectionTests Saffron.Platform.Linux.Tests.ClipboardWritingTests Saffron.Platform.Linux.Tests.WhatAFieldWouldCopyTests Saffron.Platform.Linux.Tests.Terminal.TerminalPainterTests  # as the fidelity job
$R/scripts/fidelity/check-geometry.sh $R/out/fidelity/$(date +%s)        # Xvfb; shows nothing on the desktop
$R/scripts/fidelity/check-notifications.sh $R/out/notifications/$(date +%s) # what the desktop is sent, on a private bus (feature 0049); needs python3 with gi; also in CI
$R/scripts/fidelity/check-slice1.sh   $R/out/slice1/$(date +%s)          # input, AT-SPI, frame time, 2x captures; local only
$R/scripts/fidelity/check-engine.sh   $R/out/engine/$(date +%s)          # the app on the real engine, end to end; local only
$R/scripts/fidelity/check-tool-rows.sh $R/out/tool-rows/$(date +%s)     # tool rows as one box, in the pixels, at 100, 125 and 150%; needs KWin; local only
$R/scripts/fidelity/check-text-selection.sh $R/out/text/$(date +%s)  # one selection across a thread: drags, keys, the clipboard of its own session, the pixels; needs kwin_x11, xclip; local only
$R/scripts/fidelity/check-said-box.sh $R/out/said/$(date +%s)       # what a blocked agent said, with every button in view at four sizes; needs kwin_x11, xclip; local only
$R/scripts/fidelity/window-frame/check.sh $R/out/window-frame/$(date +%s) # nested headless KWin; local only
```

Run the tests with the display hidden too, as CI's test job has none: a test that opens one passes on every desktop, and there GTK ends
the whole test process (`Failed to open display`; found 2026-12-24, run on 3391145d). Unsetting `DISPLAY` is not enough, since GTK finds
the Wayland socket through `XDG_RUNTIME_DIR`; hence the empty folder.

The repository's `.tool-versions` names Node 24 (as CI), then 25.8.0, then `system`: Saffron's sandboxed `check`
(`.saffron/commands.yml`) cannot see `~/.tool-versions`, so asdf needs one in the tree to find a Node for the privacy guard.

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
`Saffron.App` restores a different target framework on each OS, so it has `packages.windows.lock.json` and
`packages.maccatalyst.lock.json`, which cannot be generated on Linux. Both are committed: the Windows one from the
hand-back artifacts of CI run 47001504936, the Mac one made on a Mac with Xcode 27.3 (feature 0052, 2026-12-29); if one is ever missing, the project restores **unlocked** on that OS, and the
job warns and uploads the generated file. `saffron-bridge` lists every host's runtime identifier, because `PublishAot`
adds the host's own at restore and a list without it changed its lockfile on Windows and macOS (NU1004).

## Assumptions the first runs checked

What the runs of 2026-11-30 to 2026-12-03 settled; the rest is still a guess.

1. `actions/setup-dotnet` installs SDK 11.0.100 on `ubuntu-24.04`, `windows-2025` and `xcode-27`: **verified**.
2. The MAUI workloads install on `windows-2025` and `xcode-27`: **verified**. `macos-15` (Xcode 16.4) was refused: the Mac Catalyst workload 27.2 needs Xcode 27.2 and Mac Catalyst 17.0 at least. Since 2026-12-29 the Mac lockfile names `maccatalyst27.3`: the workload must be the one for Xcode 27.3, and the job's Xcode 27.2 has to change with it when it is turned on again.
3. The MAUI workload accepts `Microsoft.Maui.Controls` 11.0.10 beside its own packs: **verified on Windows** (it built).
4. `Saffron.App` builds: **verified on Windows**, and **on Mac Catalyst locally** (2026-12-03, Xcode 27.2, macOS 26.6, arm64; again on 2026-12-29 from main, Xcode 27.3, macOS 27.2.1, locked restore with the lockfile committed then). The Catalyst 27 SDK needs the UIKit scene lifecycle (MT7199), and the build trims even in Debug, so `Program.Main` roots `SceneDelegate`, which Info.plist names only as a string.
5. `TreatAsLocalProperty="RestoreLockedMode"`: no longer needed in practice, both lockfiles are committed.
6. A plain `net11.0` library referencing `Microsoft.Maui.Controls` is usable from the Windows head: **verified** (it built); and from the Mac Catalyst head: **verified locally** (it built and ran, 2026-12-03).
7. On Ubuntu 24.04 the listed packages are enough for the head to start under Xvfb: **verified** (GTK 4.14). GTK 4.14's theme framed a window drawn without a compositor; the app's stylesheet takes that off.
8. Geist renders with the same metrics on the runner: **false on Ubuntu 24.04**. With GTK 4.14 and Pango 1.52, text buttons are 2 px taller and a header's text narrower, so Main, MainMinimum and Providers missed by 2 to 40 px (CI run 47013317756). In an `ubuntu:26.04` container (GTK 4.22, Pango 1.57, as on the owner's machine) every frame is within 1 px, so the fidelity job runs there. What a 24.04 user sees is that 2 px taller text: not checked against the frames.
9. `pipx` and Semgrep 1.164.0 on `ubuntu-24.04`: **verified**.
10. Saffron's shipped definitions (`Saffron.Core`'s `Defaults/`, feature 0016 §9) land at `AppContext.BaseDirectory/defaults` in the Windows and Mac Catalyst heads, as they do in the Linux head and its `.deb`: **unverified on Windows** (added 2026-12-10, after the jobs were turned off). On Mac Catalyst the SDK left them out of the `.app` bundle; `SaffronDefaultsInMacBundle` in `Saffron.App.csproj` puts them in (**verified locally**, 2026-12-29).
10. `dotnet list package --vulnerable` keeps the sentence the job greps for: unverified (no vulnerable package yet).
11. The pinned action commits ran as the tags named: **verified** (each ran).
12. Line endings: a Windows checkout turned LF into CRLF and `dotnet format` failed (IDE0055); `.gitattributes` now sets `* text=auto eol=lf`.

## Machine prerequisites (Linux)

- Native AOT (the `saffron-bridge` executable, slice 2b) needs clang (or gcc) and zlib headers (`clang zlib1g-dev` on
  Ubuntu; the CI job installs them). Every build of the Linux head and of `tests/Saffron.Bridge.Tests` publishes the
  bridge (`src/Saffron.Bridge/Saffron.Bridge.Publish.targets`), so `dotnet build` fails without them.
- `tests/Saffron.Mcp.Tests` (feature 0039) starts a small MCP server of our own with `/usr/bin/python3` (any 3.9 or later; Ubuntu has it),
  outside the sandbox and with no network. One of its tests runs the test program again and kills it; `CrashingHost` is that second
  run and is reported as not run in an ordinary one.
- Commands run in Saffron's own sandbox ([0038](decisions/0038-saffron-runs-commands-in-its-own-sandbox.md),
  [0040](decisions/0040-the-run-tool-the-sandbox-policy-and-the-self-test.md), feature 0006): bubblewrap 0.5.0 or later at
  `/usr/bin/bwrap` and libseccomp 2.5 or later (`bubblewrap libseccomp2` on Ubuntu; the CI job installs them). No root and
  no AppArmor change on Ubuntu 24.10 and later, which ship an AppArmor profile for bwrap. **Ubuntu 24.04 ships none**:
  with its user-namespace restriction on, bwrap fails (`loopback: Failed RTM_NEWADDR: Operation not permitted`), the app
  refuses every command as `user_namespaces_off`, and `tests/Saffron.Sandbox.Tests` fails (R-056). The CI job checks that
  refusal, then installs an unconfined `userns` profile for `/usr/bin/bwrap` (the step "Give bwrap an AppArmor profile")
  so the probes run. Without bwrap or libseccomp the probes are skipped and the app refuses every command with the reason.
  The release `.deb` installs Saffron's own profile for bwrap on 24.04 (`packaging/linux/README.md`,
  [0046](decisions/0046-apparmor-profile-for-bwrap-and-the-notice.md)); the first release build must be checked on a
  24.04 machine: install, `aa-status | grep bwrap`, then an agent command runs.
  First local `.deb`, 2026-12-03 (`dotnet publish src/Saffron.App.Linux -c Release -r linux-x64 --self-contained
  -p:CreateDeb=true`, 38 MB): it carries postinst, postrm and the profile, depends on GTK, bubblewrap, libseccomp2, git
  and libsecret, and installs, starts and removes cleanly in an `ubuntu:24.04` container. Still unchecked: the profile
  loaded on a real 24.04 kernel. The package version is 0.0.0 until releases are set up (ADR 0009).
- The sandbox probes read every socket on the machine, so the test runner's own count (issue #31). Shown locally:
  `dotnet test` keeps a listening pipe at `/tmp/<guid>` for each test host and, for some, removes its file while it
  still listens, until the run ends (the pipes ignore `TMPDIR`); a process above the test host holding such a socket on
  a file system commands see makes Saffron refuse every probe (`host_socket_unsafe`, a holder in its own mount
  namespace), reproduced with a synthetic parent under `~/.cache`. On CI `/tmp` is on the ext4 root commands see; on the
  dev machine it is a tmpfs, passed over by its device, which is why the failures never showed there. **Caught on CI**
  (run 50712375367, attempt 3, with a socket watcher in the Test step): six runner pipes held by the `dotnet test`
  process lost their files at 02:37:32 and stayed until the end, and the first of 45 sandbox failures was at 02:37:32
  (two earlier watched attempts passed with none). The rigs read `/proc` without the test process's ancestors
  (`tests/Saffron.Sandbox.Tests/TestRunner.cs`; `TestRunnerTests` fails a probe file that bypasses it); Saffron's rule
  is unchanged. With it, run 50715947566 had seven orphaned runner pipes from 02:44:16 to the end and every probe
  passed; the watcher was then removed. One test read `/proc` by a table of its own and so brought the runner back
  (run 51191130585); it, and each test that counts listings, now lists its own folder's sockets only (`TestRunner.Only`).
  Build servers are still stopped before the tests, so none comes or goes while
  the probes run. The live tests (`tests/Saffron.Bridge.Tests/LiveCommandTests.cs`) use the host's table unfiltered: run
  by hand under a tool that holds such a socket, they are refused the same way.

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
- The window-frame transparency check and the tool rows check, which need KWin.
- Publishing and releases (slice 9).

## Live checks (local, by hand)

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

The nightly run that ran these on a timer is parked ([0047](decisions/0047-park-the-nightly-run.md)); it returns as a
scheduled GitHub Actions job on the owner's self-hosted runner.
