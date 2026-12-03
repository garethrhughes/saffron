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

## Jobs

| Job | Runner | What it does |
|---|---|---|
| Linux | `ubuntu-24.04` | The sandbox host's versions (information), locked restore, build (warnings are errors), the sandbox on stock 24.04 (must refuse commands as `user_namespaces_off`), an AppArmor profile for `/usr/bin/bwrap`, tests, `dotnet format --verify-no-changes`, Release build, generated tokens unchanged, the privacy guard, vulnerable-package list |
| Linux fidelity | `ubuntu-24.04`, in an `ubuntu:26.04` container (GTK 4.22, Pango 1.57) | Locked restore, build, then the GTK4 head launched under Xvfb: element boxes within 1 px of `docs/design/reference/` and sampled colours equal to the roles, six frames in three themes; the captures are kept as the `fidelity-linux` artifact |
| Windows, macOS (**off**, see above) | `windows-2025`, `xcode-27` (Xcode 27.2 selected) | Installs the MAUI workload, locked restore, build of `Saffron.Desktop.slnf` (everything but the GTK4 projects), which includes the `Saffron.App` head, and the test projects that hold on every OS |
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
`Saffron.App` restores a different target framework on each OS, so it has `packages.windows.lock.json` and
`packages.maccatalyst.lock.json`, which cannot be generated on Linux. Both were taken from the job's hand-back artifacts
of CI run 47001504936 and are committed; if one is ever missing, the project restores **unlocked** on that OS, and the
job warns and uploads the generated file. `saffron-bridge` lists every host's runtime identifier, because `PublishAot`
adds the host's own at restore and a list without it changed its lockfile on Windows and macOS (NU1004).

## Assumptions the first runs checked

What the runs of 2026-11-30 to 2026-12-03 settled; the rest is still a guess.

1. `actions/setup-dotnet` installs SDK 11.0.100 on `ubuntu-24.04`, `windows-2025` and `xcode-27`: **verified**.
2. The MAUI workloads install on `windows-2025` and `xcode-27`: **verified**. `macos-15` (Xcode 16.4) was refused: the Mac Catalyst workload 27.2 needs Xcode 27.2 and Mac Catalyst 17.0 at least.
3. The MAUI workload accepts `Microsoft.Maui.Controls` 11.0.10 beside its own packs: **verified on Windows** (it built).
4. `Saffron.App` builds: **verified on Windows**, and **on Mac Catalyst locally** (2026-12-03, Xcode 27.2, macOS 26.6, arm64; locked restore with the committed lockfile). The Catalyst 27 SDK needs the UIKit scene lifecycle (MT7199), and the build trims even in Debug, so `Program.Main` roots `SceneDelegate`, which Info.plist names only as a string.
5. `TreatAsLocalProperty="RestoreLockedMode"`: no longer needed in practice, both lockfiles are committed.
6. A plain `net11.0` library referencing `Microsoft.Maui.Controls` is usable from the Windows head: **verified** (it built); and from the Mac Catalyst head: **verified locally** (it built and ran, 2026-12-03).
7. On Ubuntu 24.04 the listed packages are enough for the head to start under Xvfb: **verified** (GTK 4.14). GTK 4.14's theme framed a window drawn without a compositor; the app's stylesheet takes that off.
8. Geist renders with the same metrics on the runner: **false on Ubuntu 24.04**. With GTK 4.14 and Pango 1.52, text buttons are 2 px taller and a header's text narrower, so Main, MainMinimum and Providers missed by 2 to 40 px (CI run 47013317756). In an `ubuntu:26.04` container (GTK 4.22, Pango 1.57, as on the owner's machine) every frame is within 1 px, so the fidelity job runs there. What a 24.04 user sees is that 2 px taller text: not checked against the frames.
9. `pipx` and Semgrep 1.164.0 on `ubuntu-24.04`: **verified**.
10. `dotnet list package --vulnerable` keeps the sentence the job greps for: unverified (no vulnerable package yet).
11. The pinned action commits ran as the tags named: **verified** (each ran).
12. Line endings: a Windows checkout turned LF into CRLF and `dotnet format` failed (IDE0055); `.gitattributes` now sets `* text=auto eol=lf`.

## Machine prerequisites (Linux)

- Native AOT (the `saffron-bridge` executable, slice 2b) needs clang (or gcc) and zlib headers (`clang zlib1g-dev` on
  Ubuntu; the CI job installs them). Every build of the Linux head and of `tests/Saffron.Bridge.Tests` publishes the
  bridge (`src/Saffron.Bridge/Saffron.Bridge.Publish.targets`), so `dotnet build` fails without them.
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
