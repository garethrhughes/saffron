# Spike S5 — the Linux keychain, and R-014

Run on 2026-11-30. Linux 7.0.0-44 (Ubuntu, KDE Plasma on Wayland), .NET SDK 11.0.100,
libsecret-1.so.0, `secret-tool`, bubblewrap, `claude` 2.1.332.

**The owner's real item (`service=saffron kind=claude-token`) was never looked up, searched,
printed, changed or deleted.** The spike code hard-codes `service=saffron-spike`, every item it
made held a dummy value, and all of them were deleted afterwards (`secret-tool search service
saffron-spike` finds nothing). Failure modes ran on a private D-Bus session with a private `HOME`
and no display. Nothing was installed. Model calls: five small haiku calls, all for point 4.

## Verdicts

| # | Question | Verdict |
|---|---|---|
| 1 | Store, read, delete from .NET without shelling out | **Pass.** P/Invoke to `libsecret-1.so.0` works, including as a NativeAOT binary with no warnings. `secret-tool` with the value on standard input also works and reads the same items |
| 2 | Failure modes fail cleanly, no file written | **Pass for three, one trap.** No bus and no provider give a clear error in under 5 ms. **A locked collection whose unlock is dismissed (or cannot be shown) makes a read return "no such item", not an error** |
| 3 | Provider on KDE here; same on GNOME? | **gnome-keyring-daemon**, even on this KDE desktop, so the path tested is the GNOME one. KWallet/ksecretd as the provider is untested |
| 4 | Can an agent's shell command read a Saffron secret from the keychain (R-014)? | **Without the scrub variable: yes, trivially. With `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1`: no, on this machine with this CLI version** — the session bus is not there to connect to. The keychain itself offers no per-application protection |
| 5 | Same for `~/.claude/.credentials.json` | **Readable with or without the scrub.** Only a filesystem sandbox closes it; running the whole CLI inside bubblewrap does (shown for a command; one token run still owed) |

## 1. The mechanism

Code: `store/SecretStore.cs` (both implementations behind the plan's `ISecretStore`),
`store/Program.cs` (a small driver).

```sh
~/.dotnet/dotnet publish spikes/s5-keychain/store/Store.csproj -r linux-x64 -c Release \
  -p:PublishAot=true -p:CppCompilerAndLinker=gcc -o spikes/s5-keychain/out/aot
spikes/s5-keychain/out/aot/s5-store libsecret selftest
spikes/s5-keychain/out/aot/s5-store secret-tool selftest
```

Measured, against the live keyring with dummy items:

| Route | Works | Round trip | Notes |
|---|---|---|---|
| **P/Invoke to libsecret** (`secret_password_storev_sync`, `…lookupv_sync`, `…clearv_sync`, with glib's `GHashTable` for the attributes) | Yes, JIT and **NativeAOT** (2.3 MB binary, zero trim or AOT warnings, `[LibraryImport]` only) | set + get + delete in 11–21 ms | No child process; the value never leaves the process except over D-Bus. The non-varargs `…v` functions are the ones to bind: the usual `secret_password_store_sync` is varargs, which P/Invoke cannot call safely |
| **`secret-tool`**, value written to its standard input | Yes | 38 ms | Value is never an argument. Needs the `libsecret-tools` package on the user's machine; errors come back as text to be pattern-matched |
| A D-Bus library (`Tmds.DBus.Protocol` is already in this machine's NuGet cache) | Not built | — | [reasoned] Would mean writing the Secret Service protocol by hand: sessions, the `dh-ietf1024-sha256-aes128-cbc-pkcs7` transfer encryption or sending in `plain`, prompts, collection aliases. That is what libsecret is. Only worth it if libsecret could not be relied on |

Both routes use the schema name `org.freedesktop.Secret.Generic` and plain attributes, so an item
stored by one is found by the other (checked both ways) and by the `secret-tool store` command
the owner already used. `saffron/<kind>/<id>` maps to attributes `service=saffron`, `kind`, `id`.

**Recommendation for the mechanism:** P/Invoke to libsecret. It is one file, has no package
dependency, works under NativeAOT, gives typed errors (`GError` domain and code) and needs only
`libsecret-1.so.0`, which GTK desktops already carry. Keep `secret-tool` out of the product.
The plan's section 2 records that the GTK4 backend's own `SecureStorage` goes through
`secret-tool`; a Saffron-owned store over libsecret avoids that dependency [not compared here].

For production code, beyond the spike: pass a `GCancellable` so a prompt that never returns can be
cancelled; run the calls off the UI thread (they block while a prompt is open).

## 2. Failure modes

`failure-modes.sh` runs all of them without a model or a display; output in
`results/failure-modes.txt`. Identical for both routes.

| Case | How tested | Result |
|---|---|---|
| No D-Bus session at all | `DBUS_SESSION_BUS_ADDRESS`, `DISPLAY`, `WAYLAND_DISPLAY` removed, empty `XDG_RUNTIME_DIR` | Error in 1–2 ms: `g-io-error 0: Cannot autolaunch D-Bus without X11 $DISPLAY`. No file |
| Bus, but no Secret Service provider | Private bus from `dbus-run-session` with a config that has no service directories (`isolated-bus.conf`), so nothing can be auto-started | Error in 3–5 ms: `g-dbus-error 2: The name org.freedesktop.secrets was not provided by any .service files`. No file |
| Collection locked, no prompt possible | Private bus, private `HOME`, a real `gnome-keyring-daemon` unlocked with a throwaway password, items stored, collection locked, no prompter on the bus | `set`: clean error, `secret-error 2: Cannot create an item in a locked collection`. **`get`: returns null, "no such item". `delete`: returns false.** No error for either |
| Collection locked, user dismisses the unlock prompt | Same, plus `fake-prompter.py` standing in for gnome-keyring's prompter on the private bus and answering every prompt as cancelled (it logged 4 prompts shown, 4 dismissed) | Exactly the same three outcomes |

"No file written": the app wrote nothing in any case. The only files in the private `HOME` were
gnome-keyring's own (`keyrings/login.keyring`, `user.keystore`), in the two cases where a keyring
daemon was running.

**The trap.** libsecret's lookup treats "locked and not unlocked" as "not found". If Saffron
took that at face value it would tell a user who pressed Cancel on the unlock prompt that he has
no token and ask him to paste it again. `GetAsync` must tell the two apart: when a lookup returns
nothing, ask the service for locked matches (`SearchItems` returns unlocked and locked items
separately; `secret_service_search_sync` without the unlock flag does the same) and report
"locked" if there is one. Not built in the spike.

Not triggered, described only: a real unlock prompt on the owner's desktop. With gnome-keyring it
is a system-modal password dialog from `gcr-prompter`; the call blocks until it is answered. On a
desktop login the `login` keyring is normally unlocked by PAM, so the prompt appears mainly after
an auto-login or when the keyring password differs from the login password.

One more to guard [reasoned from the first error message]: with no bus but with `DISPLAY` set,
GDBus tries to *start* a bus with `dbus-launch`. The store should check that
`DBUS_SESSION_BUS_ADDRESS` is set or `$XDG_RUNTIME_DIR/bus` exists before calling libsecret.

## 3. Which provider

Measured here: `org.freedesktop.secrets` is owned by
`gnome-keyring-daemon --foreground --components=pkcs11,secrets`, started as the systemd user unit
`gnome-keyring-daemon.service`, on a KDE Plasma session. `ksecretd` and `kwalletd6` are running
too and own `org.kde.secretservicecompat` and the KWallet names, but not the Secret Service name.
The service file for `org.freedesktop.secrets` on this machine points at gnome-keyring.

So everything in this spike exercised **gnome-keyring**, which is what a GNOME desktop uses:
the tested path is the GNOME path. Untested: a KDE machine where KWallet (`ksecretd`) provides
the Secret Service; KeePassXC as the provider; a machine with none. libsecret speaks the
specification, so storing and reading should work the same [inferred]; prompts, locking
behaviour and what "locked" looks like may differ and need a run on such a machine.

## 4. R-014: can an agent's command read a Saffron secret?

A dummy item (`service=saffron-spike kind=dummy id=r014`, 16 characters) and one probe,
`r014-probe.sh`, which prints only lengths and yes/no: its namespaces, whether the session bus
socket exists, `secret-tool lookup`, a direct D-Bus `OpenSession` + `SearchItems` + `GetSecrets`
from Python, and whether the credential file and keyring files are readable.

### Measured

| Where the probe ran | Session bus socket | `secret-tool lookup` | Direct D-Bus | `~/.claude/.credentials.json` |
|---|---|---|---|---|
| A. Plain shell as the user. **This is a Bash-tool command without the scrub** (S3 showed such a command sees the whole host) | present | **16 characters** | **got the secret** | readable |
| B. `bwrap` with only a new PID namespace | present | **16 characters** | **got the secret** | readable |
| C. `bwrap` with PID namespace, `/run/user/<uid>` replaced by an empty tmpfs, keyring files hidden, credential file masked | absent | fails | fails, "No such file" | **Permission denied** |
| **D. A real Bash-tool command, CLI run with `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1` and the S3 flag set** (`results/s5-r014-scrub.*`) | **absent** | **fails** | **fails** | readable, 523 bytes |

A to C need no model (`results/r014-mechanism.txt`); D is the confirming model run.

What D shows about the scrub, beyond what S3 recorded: the command gets new PID, mount and user
namespaces; `XDG_RUNTIME_DIR` is removed from its environment; and **`/run/user/<uid>` is not
there**, so the session bus socket, gnome-keyring's control socket and the systemd user socket
are all out of reach. The network namespace is shared with the host. The home directory is
visible as normal. `init` reports `sandbox_enabled: true` whenever the scrub is on.

So, on Linux with this CLI version and the scrub on, **a command cannot read the keychain**:
there is no bus to ask. Without the scrub it can, with one line of shell, and nothing would
prompt the user: the collection is unlocked for the whole session and gnome-keyring answers any
process on the session bus.

### How far that protection goes

- It is **observed behaviour of 2.1.332, not a documented promise**. The docs describe the scrub
  as removing variables; hiding the runtime directory is not stated. Saffron should run this
  probe as a test against each CLI version it accepts.
- **It is a Linux result.** macOS and Windows have no such namespace; there the question goes to
  the platform keychain (macOS can bind an item to the signed application; spike S4).
- **A command can still write.** The home directory is writable inside the namespace, so a
  command can leave something to run later outside it, as the user: a line in `~/.bashrc`, a file
  in `~/.config/autostart`, a systemd user unit. That later process has the bus. The scrub stops
  the direct read, not this. What stands in the way is the permission gate (every Bash call is
  asked, per the S3 `ask` rule) and the user reading what he approves.
- **The model can ask to leave the sandbox.** In one run a sandboxed command failed for an
  unrelated reason and the model retried with `"dangerouslyDisableSandbox": true` in the tool
  input. The request went to the bridge, and the retried command still ran inside the scrub's
  namespace (bus still absent). Saffron's gate should refuse any Bash input carrying that field,
  and pass `"sandbox":{"allowUnsandboxedCommands":false}`.
- A distribution whose session bus listens on an abstract socket, not a path, would be reachable
  through the shared network namespace [reasoned; not the case here or on any systemd user
  session].
- The Read tool, MCP servers and hooks are not Bash commands and are not in the namespace. They
  cannot speak D-Bus; Read can open files, which matters for point 5.

### What would actually stop it, option by option

| Option | What it really protects against, for a command running as the same user |
|---|---|
| **Per-application access in the Secret Service** | Nothing here. The specification has no caller identity; gnome-keyring gives every item in an unlocked collection to any process on the session bus [from knowledge of the specification and daemon, consistent with A and B above; not separately tested]. KWallet can ask per application, but identifies the application by a name the caller supplies. The `org.freedesktop.portal.Secret` portal gives a per-application key only to sandboxed (Flatpak) applications. A separate, locked collection for Saffron would mean a password prompt at every start, and once unlocked it is open to every process again |
| **An encrypted item whose key the agent cannot reach** | Only as good as where the key lives. Anything stored for the user (a file, the kernel user keyring, a TPM-sealed blob) is equally available to a command running as that user. The one place a command cannot reach is Saffron's own memory, filled from a passphrase the user types at each start (`ptrace_scope` is 1 here, so a child cannot read its parent's memory, and the scrub hides `/proc` as well). That buys protection only against the "leave something for later" route, at the price of a prompt on every launch, and something left for later can also wait for the passphrase. Poor value |
| **A filesystem and D-Bus sandbox for agent commands** | The real control. Two forms. (a) *The scrub*, measured above: removes the bus. (b) *bubblewrap around the whole CLI* (`claude-in-bwrap.sh`): bubblewrap is installed here (`/usr/bin/bwrap`) and case C shows a command inside it loses the bus, the keyring files and the credential file together. The CLI starts inside the wrapper (`results/s5-cli-in-bwrap-start.*`, no credential: `init`, then "Not logged in"). Not yet shown: a full agent run inside it, because the wrapper hides the login this spike had to use; and whether the scrub's own namespace still works when nested |
| **The CLI's own sandbox settings** (`sandbox.filesystem.denyRead`, passed in `--settings`) | Should cover file reads, and its docs list Unix-socket blocking. **On this machine it did not work in either form tried.** With `denyRead` alone every command failed with `bwrap: Can't get type of source …/work/.mcp.json`; with `enabled: true` every command failed with `apply-seccomp: write /proc/self/setgroups (nested userns is capability-restricted…)` (Ubuntu's `kernel.apparmor_restrict_unprivileged_userns=1`). `failIfUnavailable: true` did not stop the run at start-up. It fails closed, so it is safe but unusable; not investigated further |
| **Accept it, with the bridge's gate as the control** | The gate sees every Bash call (with the `ask` rule) and can refuse `secret-tool`, `busctl`, `dbus-send`, `gdbus` and paths under `~/.claude`. As a pattern match it is defeated by any indirection (`python3 -c`, a script written first, a glob). It is a tripwire and a record, not a boundary |

## 5. `~/.claude/.credentials.json`

It is the owner's own CLI login, not something Saffron stores, and it is an ordinary file in his
home directory: readable by a Bash-tool command with the scrub (D: 523 bytes) and without (A).
The Read tool can open it too; a read outside the working directory goes to the permission gate.

Which of the options close it:

- The scrub: **no**. Per-application keychain access, an encrypted item: not relevant, it is a file.
- The CLI's `denyRead`: would, **but did not run here** (above).
- **bubblewrap around the whole CLI: yes** for commands (C: "Permission denied"), and for the
  Read tool as well, since the CLI itself is inside. This is the only option that closed it.
- The gate: can refuse the obvious paths; same weakness as above.
- Outside Saffron: the owner not being logged in to the CLI on the machine he runs Saffron on
  (Saffron uses its own token and config directory and does not need that login).

## Recommendations

**ADR 0007 (secrets).**

1. Linux: `ISecretStore` over **P/Invoke to `libsecret-1.so.0`**, attributes `service=saffron`,
   `kind`, `id`, schema `org.freedesktop.Secret.Generic`. No `secret-tool`, no D-Bus library.
2. Three outcomes the interface must be able to report, not two: found, not found, and
   **unavailable or locked** (with which). A null from the library is checked against the locked
   list before it is called "not found".
3. Check for a session bus before calling the library. No fallback store: if there is no
   provider, say so and stop, as the plan already has it.
4. Tested against gnome-keyring only; a KWallet-as-provider run is still owed before Linux is
   called supported on KDE in general.

**R-014 (an agent command reading a stored secret).**

1. Keep `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1` as a hard requirement of the adapter on Linux; with
   it the keychain is out of reach of agent commands, and without it it is one command away.
   Make the probe a test that runs for each accepted CLI version, since the behaviour is
   undocumented.
2. Refuse `dangerouslyDisableSandbox` at the gate and set `allowUnsandboxedCommands: false`.
3. Decide whether to **run the CLI inside bubblewrap on Linux** as the second layer. It is the
   only thing found that also closes the owner's own credential file and does not depend on an
   undocumented CLI behaviour, and it costs a dependency on `bwrap` being installed and a set of
   hidden paths to maintain. I would take it if the token run below passes, and make it "on when
   `bwrap` is present" with the Providers card saying which.
4. Record as accepted residual risk: a command the user approves can write into his home
   directory and so arrange to run later with full access. No option here removes that short of
   confining writes to the worktree, which is the CLI sandbox that does not run on this machine.
5. macOS and Windows are open and belong with S4: neither has the namespace the scrub relies on.

## Needs the owner

- **One run with the token** (two small haiku calls), from a terminal where
  `CLAUDE_CODE_OAUTH_TOKEN` is exported: `spikes/s5-keychain/owner-r014.sh`. It runs an agent
  command inside the bubblewrap wrapper, with and without the scrub, against a dummy item it
  creates and deletes. Expected both times: bus absent, lookup fails, credential file "Permission
  denied". If the scrub variant fails to run commands at all, nested namespaces are the cause
  and the wrapper would have to replace the scrub's isolation, not sit outside it.
- The decision in R-014 point 3.
- Optionally: whether he wants to stay logged in to the CLI on this machine (point 5).

## Files

| Path | What |
|---|---|
| `store/SecretStore.cs`, `store/Program.cs` | The two implementations and a driver that never prints a value |
| `failure-modes.sh`, `locked-cases.sh`, `isolated-bus.conf`, `fake-prompter.py` | Point 2, all on a private bus |
| `r014-probe.sh`, `claude-in-bwrap.sh`, `owner-r014.sh` | Points 4 and 5 |
| `results/` | `failure-modes.txt`, `r014-mechanism.txt`, and the four CLI runs (raw stream and summary each) |

The CLI runs used the S3 harness in `spikes/s3-cli/` (existing login, default config directory).
Semgrep: NOT RUN (throwaway spike code).
