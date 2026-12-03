# Linux packaging

What Saffron adds to the GTK4 backend's Linux packages. The backend builds the `.deb`
(`dotnet publish src/Saffron.App.Linux -c Release -r linux-x64 --self-contained -p:CreateDeb=true`); the package is named after the
build channel ([ADR 0044](../../docs/decisions/0044-build-channel.md)): `saffron` for a release.

| File | What it is | How it gets into a build |
|---|---|---|
| `apparmor/saffron-bwrap` | AppArmor profile for `/usr/bin/bwrap` on Ubuntu 24.04 (R-056, [ADR 0046](../../docs/decisions/0046-apparmor-profile-for-bwrap-and-the-notice.md)) | `Saffron.Platform.Linux` copies it beside the app as `apparmor/saffron-bwrap`, so every build (dev, AppImage, `.deb`) has it under the app folder |
| `deb/postinst` | Installs and loads the profile as `/etc/apparmor.d/<package>-bwrap`, only where AppArmor restricts user namespaces and no other profile names `/usr/bin/bwrap` | `Saffron.Deb.targets` (imported by `src/Saffron.App.Linux`) copies it into `DEBIAN/` after the backend stages the package and before `CreateDeb` builds it; the build fails if the profile is not staged |
| `deb/postrm` | On remove or purge, unloads and deletes that file (only if it carries Saffron's marker) | same |

Keep the marker comment ("Saffron's AppArmor profile for bubblewrap") in the profile: postinst and postrm touch only a
file that has it. To try the scripts, run them in an `ubuntu:24.04` container with a stub `apparmor_parser` on `PATH`
and the profile at `/usr/lib/saffron/apparmor/saffron-bwrap` (ADR 0046 lists the cases run). The AppImage has no
install step: its users get the app's one-time notice with the commands instead.

**After building a `.deb` locally**, put the lockfiles back (`git checkout -- '*packages.lock.json'`): a publish with
`-r linux-x64` rewrites them for that runtime, and CI's `restore --locked-mode` then fails with NU1004. A release
build in CI should publish in its own job after the locked restore, never commit the lockfiles it changes.
