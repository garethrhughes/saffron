# AGENTS.md — Saffron

This file is the project's instructions for every coding agent. Claude Code loads it
through `CLAUDE.md`, which is only the import `@AGENTS.md`; edit this file, never
`CLAUDE.md`.

## Active Skillset: dotnet

Agents follow `.claude/RULES.md` plus the `dotnet` overlay, `.claude/rules/dotnet.md`
([ADR 0001](docs/decisions/0001-switch-skillset-to-dotnet.md)). Its C# conventions,
typed options, lockfile, logging and testing principles apply. Saffron has no server and
no browser UI, so the overlay's ASP.NET Core, EF Core migration, request-middleware,
`IHttpClientFactory` and cloud secrets rules do not apply as written. The overrides are
listed under [Overrides of the shared rules](#overrides-of-the-shared-rules). This file
wins where they differ. The files under `.claude/` and `.opencode/` are an upstream copy:
do not edit them.

## Status

The architecture plan is approved
([proposal 0001](docs/proposals/0001-architecture-plan.md), 2026-11-30). Slices 0 and 1
are built and merged ([feature 0001](docs/features/0001-slice-1-shell-and-streaming-thread.md)).
**Slice 2 is complete (2026-12-03)** ([0019](docs/decisions/0019-slice-2-in-four-parts.md)): 2a tools,
2b permissions, 2c projects, 2d snapshots and the diff, 2e Saffron's own command sandbox (features 0002 to 0006),
and the design answers of 2026-12-01; the owner answered its review on 2026-12-03. **Slice 3, agents and skills as
files, is in four parts** ([0048](docs/decisions/0048-slice-3-in-four-parts.md)); 3a, the files, is built (2026-12-06;
[feature 0007](docs/features/0007-slice-3a-agent-and-skill-files.md), infosec passed with comments).
3b, declared output, is built (2026-12-07; [feature 0008](docs/features/0008-slice-3b-declared-output.md), spawn contract 11;
infosec passed with comments, fixed; the returned block is a placeholder, DQ-86).
3c, import, is built (2026-12-07; [feature 0009](docs/features/0009-slice-3c-import.md)): **slice 3's exit is met** (the imported
`developer` returned valid JSON live); infosec passed with comments, fixed; 3d, the Agents and skills destination, is built (2026-12-07; [feature 0010](docs/features/0010-slice-3d-agents-screen.md): the
Markdown view, save, Try in a thread; geometry within 1 px; infosec passed with comments, fixed). Slice 3's live scenarios pass in `check-live.sh` (the agents launch, 2026-12-07; brief 0010, section 9). **The designer's 2026-12-07 answers are built** (DQ-65 to DQ-88, which replaces the placeholders DQ-86 to DQ-88; [build plan](docs/design/DELTA-2026-12-07-build-plan.md), [0049](docs/decisions/0049-applying-the-2026-12-07-design-answers.md); infosec passed with comments, fixed); The designer's third round (DQ-89 to DQ-107) is built. **The designer's 2026-12-08 answers (DQ-108 to DQ-152) are built** ([feature 0015](docs/features/0015-the-2026-12-08-design-answers.md), [0057](docs/decisions/0057-applying-the-2026-12-08-design-answers.md); reviewer and infosec passed; DQ-153 to DQ-163 are with the designer). **Slice 3e, the skills manager, is brought forward from slice 8** ([0050](docs/decisions/0050-the-skills-manager-comes-forward.md)): step 1, skill files, is built ([feature 0011](docs/features/0011-slice-3e-skill-files.md); infosec passed with comments, fixed); step 2, the manager, is built (2026-12-07; [feature 0012](docs/features/0012-slice-3e-skills-manager.md): import from a file or https Git address, Import again, Export, Duplicate, Add; geometry within 1 px; infosec BLOCK, fixed and re-checked; whether commands may run a skill's scripts (R-059) and the clone outside the sandbox (R-061) are the owner's). **Slice 4, the workflow engine, is in three parts** ([0051](docs/decisions/0051-slice-4-in-three-parts.md)); 4a, workflow files and agent steps, is built (2026-12-07; [feature 0013](docs/features/0013-slice-4a-workflow-files-and-agent-steps.md): workflow files, agent steps, the agent chip's Workflows section, step header rows; reviewer and infosec re-checked; the live two-agent workflow passes in `check-live.sh`'s workflows launch; R-063 accepted by the owner; [0055](docs/decisions/0055-slice-4as-decisions.md)). **4b, the other blocks, is built** (2026-12-10; [feature 0016](docs/features/0016-slice-4b-the-other-blocks.md), [0058](docs/decisions/0058-slice-4bs-decisions.md): conditions, `if`, `loop`, `gate`, `run` with `.saffron/commands.yml`, `thread.diff`, `report`, Saffron's own root with a shipped developer, reviewer and Build with review, the preamble; every block but `publish` and `call` runs; reviewer and infosec passed; the sandbox hardened on the way, R-066, R-067; its live scenarios are written, not yet run). **4c (the strip, Stages, the Feature cycle) is built** (2026-12-14; [feature 0018](docs/features/0018-slice-4c-strip-stages-feature-cycle.md), [0061](docs/decisions/0061-slice-4cs-decisions.md) amended as built; four streams, each reviewed; R-069 and R-070 accepted by the owner; **slice 4's exit is met**: the owner's live S4c-1 passed in `check-live.sh`, 2026-12-17). **Saffron ships a workflow skill and a `workflow-author` agent, built** (owner, 2026-12-14; reviewer and infosec passed with comments, fixed; [feature 0019](docs/features/0019-the-workflow-skill-and-agent.md), [0062](docs/decisions/0062-saffron-ships-a-workflow-skill-and-agent.md): its own root carries skills, amending 0058 point 9). **Slice 5, publish and many threads, is in four parts** ([0063](docs/decisions/0063-slice-5-in-four-parts.md)); 5a, the review rule and the Commit panel, is built (2026-12-14; [feature 0020](docs/features/0020-slice-5a-commit.md), [0065](docs/decisions/0065-slice-5a-stream-as-decisions.md): streams A and B merged; reviewer and infosec passed with comments; R-071 accepted by the owner as a security exception; the owner's answers are [0063](docs/decisions/0063-slice-5-in-four-parts.md) points 9 and 10; AC-8, Run another workflow, parked by the owner as issue #27). **After 5a, features 0022 to 0033 are built** (2026-12-14 to 2026-12-18; each reviewed and, where it touches security, through infosec): command output and staying in the folder (0022), working in the sandbox (0023), network for an approved run (0024) and registries through Saffron's proxy (0025), workflow rounds that work (0026), a waiting card comes into view (0027), loops that escape when stuck (0028), a small model names each thread (0029; re-checked 2026-12-21: reviewer PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS, fixed), the agent list at full height (0030), allowing reading and builds for a thread (0031, R-083 accepted by the owner), an agent that writes must read (0032), and Page Down in a file that fits (0033). **Project commands with no wiring are built** (issue #28; 2026-12-21; [feature 0034](docs/features/0034-project-commands-with-no-wiring.md), [0074](docs/decisions/0074-project-commands-with-no-wiring.md) amended as built: detection, the per-project store, `command-finder`, the acceptance card, sources; six streams, each reviewed; infosec APPROVED WITH EXCEPTION; R-084 and R-085 accepted and point 6 confirmed by the owner, 2026-12-21). **Slice 5b, publish and push, is built** (2026-12-21; [feature 0035](docs/features/0035-slice-5b-publish-and-push.md), [0075](docs/decisions/0075-slice-5b-publish-and-push.md) amended as built: streams A, B and C, each reviewed; infosec APPROVED WITH EXCEPTION, findings fixed; R-086 and R-087 accepted, the two as-built decisions and PIA 0004 confirmed by the owner, 2026-12-22). **Slice 5c, pull requests and checks, is built** (2026-12-22; [feature 0036](docs/features/0036-slice-5c-pull-requests-and-checks.md), [0076](docs/decisions/0076-slice-5c-pull-requests-and-checks.md): streams A1, A2, B, C, each reviewed; infosec APPROVED WITH EXCEPTION after fixes; R-088 accepted, PIAs 0004 and 0005 confirmed and the quiet background checks kept by the owner, 2026-12-22); **slice 5's exit, first half, is met in code** (the cycle can end in an open pull request; not yet proven live). **Slice 5d, many threads, is built** (2026-12-22; [feature 0037](docs/features/0037-slice-5d-many-threads.md), [0077](docs/decisions/0077-slice-5d-many-threads.md): the running cap and queue, All threads, Settings General, notifications that name the thread; streams A, B, C and the join, each reviewed; infosec APPROVED WITH EXCEPTION, findings fixed; R-089 and R-090 accepted and PIA 0006 confirmed by the owner, 2026-12-22; its live scenarios are written, not yet run); **all four parts of slice 5 are built**. Before slice 6 come the issues labelled `before-slice-6` (owner, 2026-12-22). Slice 4 was paused (owner, 2026-12-07) until slice 3 had the code review it never had; **it resumed the same day, 4a through `create-feature`** (owner: "Yes, but use create-feature to tackle 4a"). Review 0001's Minors and nits are fixed (2026-12-07, [0054](docs/decisions/0054-fixing-slice-3s-code-review-the-minors-and-nits.md)); reviewer PASS WITH COMMENTS, infosec APPROVED; two load rules (skills need Read, a model the provider lists) are for the owner's review. Slice 3's code review Majors are fixed (2026-12-07, [0053](docs/decisions/0053-fixing-slice-3s-code-review-the-majors.md)); review 0001 marks each. The review is done (2026-12-07, [review 0001](docs/reviews/0001-slice-3-code-review.md): five parts BLOCK, two pass with comments); its fixes come next. Changes pass a named reviewer before Saffron commits them, and Saffron ships a developer, a reviewer and a workflow ([0052](docs/decisions/0052-review-before-commit-and-shipped-defaults.md); built in 4b and 5). Issue #19 is done: tests wait on definite signals, never on time ([0056](docs/decisions/0056-tests-wait-on-definite-signals.md)). A `.deb` builds (`dotnet publish src/Saffron.App.Linux -c Release -r linux-x64 --self-contained
-p:CreateDeb=true`) and installs on Ubuntu 24.04; releases are not set up yet. CI on Linux is green again (2026-12-21, run 50717295848) after being red from 2026-12-17: CI's SDK had rolled forward past the lockfiles (NU1004), then the test runner's own orphaned pipes made the sandbox probes refuse commands (issue #31, fixed in the tests); `global.json` now pins SDK 11.0.101 exactly (`rollForward: disable`, owner, 2026-12-21), so a new SDK patch is a deliberate bump of `global.json` and the lockfiles together. `src/Saffron.App`'s two lockfiles restore only on Windows and macOS: the Windows one is still on 11.0.0; the Windows and Mac Catalyst jobs are off by the
owner's decision of 2026-12-03 ([docs/ci.md](docs/ci.md)).

## What Saffron is

A desktop app for running coding agents and multi-step workflows against project
folders. One window: projects and threads in a side panel, one thread in the middle,
a diff panel beside it, a terminal drawer below. A thread runs either one agent or a
named workflow such as Architect, Developer, Reviewer with a review loop.

## Read before deciding

1. `docs/proposals/0001-architecture-plan.md`: the approved plan, and
   `docs/decisions/README.md`: the decisions it produced.
2. `docs/design/README.md`: the handoff. Every screen with its build notes.
3. The frame for the screen in hand, `docs/design/<Name>.dc.html`. It is plain HTML
   with inline styles: read sizes, spacing and colours from it, do not round them.
4. `docs/design/WsStates.dc.html`: thread states, what a thread stores, the event log.
5. `docs/design/tokens.css`: the colour roles for the three themes.
6. `docs/design/reference/`: a render of every frame in each theme, with element boxes.

The `.dc.html` files are design source. Do not import them, run them, or copy their
`{{theme}}` holes and bottom script into the app. The renders in `docs/design/reference/` were
made from them by the owner; use those, do not re-render.

## Settled decisions

Do not revisit these without the owner saying so. Detail is in the linked record.

- .NET MAUI desktop app on .NET 11: Windows and macOS (Mac Catalyst) on the supported
  targets, Linux on the experimental GTK4 backend from `dotnet/maui-labs`, as its own
  head project ([0002](docs/decisions/0002-maui-desktop-shell.md),
  [0004](docs/decisions/0004-target-dotnet-11.md), risk R-001).
- Skillset is `dotnet`: C# for app code
  ([0001](docs/decisions/0001-switch-skillset-to-dotnet.md)).
- Native MAUI XAML with compiled bindings and `CommunityToolkit.Mvvm`. One window, no
  Shell, no Blazor, no web view
  ([0003](docs/decisions/0003-native-maui-xaml-renderer.md)).
- Works with a Claude token first: the subscription token, then an API key. Every model
  call goes through an agent-turn provider interface, so another provider (Amazon
  Bedrock) is a new adapter and no core change. The first adapter drives the installed
  Claude Code CLI ([0006](docs/decisions/0006-provider-interface-claude-code-cli-first.md)).
- Slice 2a, amending 0006: Bash is not offered until 2b; an untested CLI version is blocked,
  with "Use this version anyway" per pinned binary once the preflight passes
  ([0020](docs/decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md), points 2 and 6).
- Agents, skills, workflows, schedules and connections (without secrets) are Saffron's
  own files under `.saffron/` in a project and `~/.saffron/` for every project. Threads
  and events are a SQLite database in the OS app-data folder. Saffron does not read or
  write `.claude/`, `.mcp.json` or any other tool's files to find definitions; import and
  export are the only bridges ([0005](docs/decisions/0005-app-data-sqlite-and-saffron-files.md)).
- Secrets live only in the OS keychain, through `ISecretStore`, with no fallback
  ([0007](docs/decisions/0007-secrets-keychain-store.md)).
- The engine runs in the app process in UI-free assemblies. The agent runtime sees one
  MCP server, `saffron-bridge`, backed by an in-app hub that gates every tool. No
  listening port ([0008](docs/decisions/0008-process-boundaries.md)).
- Workflows have names, are shown top to bottom, and are YAML files built from agent,
  loop, if, gate, run, publish, call and report blocks. An agent declares the JSON it
  returns; the UI and conditions read only that
  ([0010](docs/decisions/0010-workflow-format-v1.md)).
- Thread states, `needs_you` reasons and event kinds; a cap on working threads with a
  Queued state; a thread copies its workflow, agents and skills when it starts
  ([0011](docs/decisions/0011-thread-model.md)).
- The app runs git itself and takes shadow snapshots. Agents never commit or push.
  Nothing is committed, pushed or opened as a pull request without the user approving
  it ([0012](docs/decisions/0012-git-snapshots-and-publish.md)).
- Terminal: a pseudo-terminal driven from .NET with a native view; command tabs are an
  ANSI log view ([0013](docs/decisions/0013-terminal.md)).
- Gmail and MCP servers are connections an agent can be given. Google Calendar, GitHub
  and stdio MCP servers are in scope too. A workflow can run on a local cron schedule;
  there is no always-on watcher
  ([0016](docs/decisions/0016-schedules-replace-no-inbox-watching.md)).
- The side panel has a Scratchpad for threads with no project folder.
- An email is never sent without the user approving the exact text.
- Layout follows the T3 Code model (projects, threads, diff, terminal). Visual
  language follows Squirrel Notes: 56px rail, library-style side panel, Geist for
  text, Geist Mono only for literal things (paths, commands, model names, counts),
  semantic colour roles per theme and never a raw hex in a component. Colours are
  generated from `tokens.css`; UI work is checked against `docs/design/reference/`
  ([0015](docs/decisions/0015-design-fidelity.md)).
- Performance budgets are targets, fixed after spike S2
  ([0017](docs/decisions/0017-performance-budgets.md)).
- Releases are unsigned builds on GitHub with an in-app update check
  ([0009](docs/decisions/0009-packaging-and-updates.md)).
- Slice 2 is built in four parts: tools, permissions, projects, snapshots and diff
  ([0019](docs/decisions/0019-slice-2-in-four-parts.md)).
- Saffron runs every agent command in its own sandbox, through one `run` tool for every provider;
  the CLI's Bash and sandbox are not relied on. Linux uses bwrap and libseccomp; macOS and Windows
  commands are paused; built as slice 2e ([0038](docs/decisions/0038-saffron-runs-commands-in-its-own-sandbox.md),
  proposal 0002, spike S10). A Mac's sandbox is Seatbelt, weaker than Linux's in named places ([0090](docs/decisions/0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md), owner, 2026-12-30, security exception; probed in feature 0053, not built; what is fixed for a platform comes from its sandbox, `CommandPlatform`, feature 0054). Commands may use Unix sockets, with host sockets covered, and every agent is told about the sandbox
  in Saffron's hidden preamble ([0067](docs/decisions/0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md), owner, security exception). A run the user approves may have the network, and every command may reach the user's package registries through Saffron's proxy ([0068](docs/decisions/0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md), owner, security exception; features 0024 and 0025).
- Saffron's sandbox binds the toolchain folders the user lists in their own settings (never a project file) read-only,
  with a deny list of credential and Saffron folders; amends 0038 and 0040
  ([0059](docs/decisions/0059-the-sandbox-mounts-named-toolchain-folders-read-only.md), R-065 accepted by the owner).
- Commands reach the package registries on the user's list (npm, NuGet, PyPI, crates.io by default) over HTTPS through a
  per-run Unix-socket proxy in Core and a forwarder mode of Saffron's own binary in the sandbox; no host port (ADR 0068 points 4 to 8,
  [feature 0025](docs/features/0025-registries-through-saffrons-proxy.md), R-080 accepted by the owner).
- A workflow loop ends and asks when a round changes nothing or an agent returns `blocked`, and a check can be judged against an accepted baseline ([0069](docs/decisions/0069-workflow-loops-escape-when-stuck.md), owner, 2026-12-15; feature 0028). One more round takes an optional note for the round's first agent (amendment 5; issue #36).
- A host socket that closes as a command starts does not stop it: the sandbox is started again from a new listing, never once the command may have run ([0080](docs/decisions/0080-a-host-socket-that-closes-as-a-command-starts.md); issue #63). The user's row names a socket that refuses a command, never the agent; a socket file nothing listens on is still covered (issue #31).
- A command's 0 counts as success only with the status line of Saffron's own outer shell; without it the result is unknown, an error, and a workflow's step fails with Retry ([0079](docs/decisions/0079-a-command-whose-exit-status-is-lost-never-passes.md); issue #58). A failing check that may not have run to its end is never judged as passed against its baseline ([0069](docs/decisions/0069-workflow-loops-escape-when-stuck.md) amendment 3; issue #60; R-082 (5) waits for the owner).
- Every git folder below the working folder when a command starts is read-only to it, and a repository's settings are shown to commands only as git needs them, reflogs without the passwords in addresses, in every kind of thread; a `.git` that is a link, or more than about 450 repositories, refuses the command; a repository a thread's own command made in its worktree or the Scratchpad stays that thread's to change ([0081](docs/decisions/0081-git-folders-in-the-working-folder-are-read-only.md), owner, 2026-12-23, security exception; R-003 as rewritten accepted).
- What git would run as the user at a commit, push or worktree (filters, signing, hooks, helpers) is refused where an agent could change it, in any of the project's folders; a project that holds the user's own git settings file (the home folder, some dotfiles) can't commit, push or make a worktree from Saffron, only My checkout ([0075](docs/decisions/0075-slice-5b-publish-and-push.md) amendments 2 to 7; owner, 2026-12-23; R-086 accepted).
- No Flatpak target: Linux releases are AppImage and `.deb` ([0039](docs/decisions/0039-drop-the-flatpak-target.md)).
- A workflow step is its own agent with its own tools and session, sent its `with:` values as fenced data before its task,
  which comes last; the handoff is one store write; an unreadable copy fails that thread closed
  ([0055](docs/decisions/0055-slice-4as-decisions.md); R-063 accepted by the owner).
- A workflow's `run` of a project command can be `optional: true`; the shipped workflows run without a check command and say no tests ran; the Scratchpad is unchanged ([0064](docs/decisions/0064-a-workflows-check-command-is-optional.md), owner, 2026-12-14).
- Saffron's own root ships only the `developer`, `reviewer` and `workflow-author` agents, the `saffron-workflows` skill and Build with review; Feature cycle and its four agents are the user's to write, and the engine features built for it are tested on a fixture ([0071](docs/decisions/0071-saffron-ships-only-developer-reviewer-and-workflow-author.md), owner, 2026-12-15).
- A thread can allow reading commands, and known builds and tests, from the approval card: a positive allowlist of parsed forms, failing closed, never git, never the network, shown on the thread and withdrawable ([0072](docs/decisions/0072-allow-reading-and-builds-for-a-thread.md), owner, security exception; feature 0031).
- A project's build, lint and test commands are detected from fixed templates (repository files only choose; owner: "Only to choose") or named by Saffron's own read-only `command-finder`, and kept in Saffron's store, never the repository. A repository's `.saffron/commands.yml` and an agent-named set are listed to agents and offered Allow for this thread only after the user accepts that exact content once (owner: "Accept once") ([0074](docs/decisions/0074-project-commands-with-no-wiring.md); feature 0034).
- Saffron pushes a thread's branch itself, on the user's press, with the user's system git credentials, never forced; a `publish` step stops for it and Build with review ends with one; the push switch is off at first, then remembered per project; one hooks answer covers commits and pushes ([0075](docs/decisions/0075-slice-5b-publish-and-push.md), owner, 2026-12-21; amends 0063 and 0010; feature 0035).
- Saffron opens a GitHub pull request on the user's press, with title and body shown and editable first, using the git credential helper's token or one pasted into the keychain, sent only to api.github.com; it waits for checks and, if asked, removes a merged thread's worktree only if unchanged; background checks never prompt ([0076](docs/decisions/0076-slice-5c-pull-requests-and-checks.md), owner, 2026-12-22; R-088 accepted).
- At most two threads work at once by default (a setting, 1 to 10). Only a new thread queues; a message, Retry or an answer to a thread that has begun runs at once. Queued threads start by themselves as slots free, but those still queued when Saffron closed are paused until the user presses Resume (owner: "if I re-open the app it pauses until I resume"). Saffron opens on All threads ([0077](docs/decisions/0077-slice-5d-many-threads.md), owner, 2026-12-22; amends 0011; feature 0037).
- An agent that lists Write or Edit without Read does not load; its problem says to add Read, and the importer never adds it ([0073](docs/decisions/0073-an-agent-that-writes-must-read.md), owner, 2026-12-17; feature 0032).
- The CLI may load only its own built-in plugins: `init` naming any other fails the turn, and the preflight's canary plants two project plugins with hooks; spawn contract 12, amends 0020 and 0029 ([0078](docs/decisions/0078-only-the-clis-own-plugins-may-load.md); issue #38).
- With no agent chosen, the assistant carries two shipped skills, `saffron-files` and `saffron-workflows`, from Saffron's own root only; it, and an agent given either, can call `check_saffron_file`, which says whether Saffron would load a file in the thread's `.saffron/`, writes nothing and never quotes a file outside the working folder; spawn contract 13 (14 since feature 0039, which adds the tools of the user's connections), amends 0071, 0008 and 0038 ([0082](docs/decisions/0082-the-assistant-knows-saffrons-own-files.md), issue #40; feature 0038, built, reviewed 2026-12-23 (reviewer PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS), fixed).
- Connections (slice 6; 6a built 2026-12-23, [feature 0039](docs/features/0039-slice-6a-connections-engine.md), R-092 and R-093 accepted; 6b built 2026-12-24, [feature 0040](docs/features/0040-slice-6b-connections-screen.md): the Connections page, values in the keychain, a project's own file; R-095 accepted, R-092 accepted for a project's servers too; Squirrel Notes used live by the owner; 6c built 2026-12-25, [feature 0042](docs/features/0042-slice-6c-web-servers-and-import.md): web servers and Import a config; R-097 accepted by the owner, 2026-12-25; 6d built 2026-12-26, [feature 0043](docs/features/0043-slice-6d-browser-sign-in.md): browser sign-in; R-094 and who gets the access (R-097) accepted by the owner, 2026-12-26; not yet tried with a real service): a local MCP server runs as the user, outside the sandbox; a project's `connections.yml` is accepted once per content; new and changed tools start on Ask me, and a project's workflow always asks; a grant is on the connection, never in an agent's file; browser sign-in is included, with a port on 127.0.0.1 only while it lasts; four parts, 6a to 6d; amends 0008 ([0083](docs/decisions/0083-connections.md), owner, 2026-12-23, security exception).
- The designer's answers of 2026-12-27 are built one round at a time ([feature 0047](docs/features/0047-the-2026-12-27-design-answers.md)): the tool rows and rounds A to F are built (2026-12-28; round D brought Settings › Projects and › Sandbox; reviewer and infosec passed; PIA 0010 and the additions to R-071 and R-086, commits and pushes without hooks, accepted by the owner, 2026-12-28); G, replies as Markdown, is built (2026-12-28; reviewer PASS WITH COMMENTS and infosec APPROVED WITH COMMENTS, both of 1d61cb73); H, the answers of 2026-12-28, is built (2026-12-29; reviewer and infosec passed), with the notification of DQ-438 (PIA 0006's addition accepted by the owner, 2026-12-29); I, the answers of 2026-12-29, is built (2026-12-30; reviewer and infosec passed; removing a project asks first and deletes what Saffron keeps of it, PIA 0010's addition accepted by the owner, 2026-12-30). Selecting text across a thread and its right-click menu are built ([feature 0048](docs/features/0048-selecting-text-across-a-thread.md), parts 1 and 2, 2026-12-28; reviewer and infosec passed; PIA 0001's additions accepted by the owner, 2026-12-28); part 3 (cards, panels, files, dialogs) is built (2026-12-28; reviewer and infosec passed; PIA 0001's words accepted by the owner). A scroller never has a colour of its own: GTK paints it over 40 px at each end; the colour goes on what the scroller stands in (`ScrollViewColourTests`).
- A model can answer a thread's command approvals for the user ([0086](docs/decisions/0086-a-small-agent-answers-approvals.md), owner, 2026-12-28, security exception; R-100 accepted; feature 0046: the full test passed for Sonnet 5.6; the engine is built and reviewed, 2026-12-28; the page, step 3, is built, 2026-12-29: the switch is in the permission chip's list, the model in Settings, Providers; reviewer PASS WITH COMMENTS and infosec APPROVED WITH COMMENTS, fixed; its live scenarios passed, 2026-12-29 (S46-0 to S46-2, Claude Code 2.1.355, Sonnet 5.6); only the user's press turns either, `CheckerSwitchPlacementTests`): the model is a setting of each provider, never named in Core.
- Replies are drawn as Markdown by Saffron's own parser; nothing in a reply is fetched. A link opens in the user's browser only on their press, after a dialog shows its whole address; http and https only, Linux only ([0084](docs/decisions/0084-replies-are-drawn-as-markdown.md), owner, 2026-12-25, security exception; R-096 accepted; feature 0041, built).
- Slice 7, the terminal drawer, is in three parts: 7a the drawer and command tabs (built 2026-12-27, [feature 0044](docs/features/0044-slice-7a-the-drawer-and-command-tabs.md)), 7b the user's own shell, outside the sandbox (built 2026-12-27, not yet tried on a real desktop, [feature 0045](docs/features/0045-slice-7b-your-shell.md)), 7c background commands, left out for now ([0085](docs/decisions/0085-slice-7-in-three-parts.md), owner, 2026-12-26, security exception; R-074's addition, R-098 and R-099 accepted).
- Before slice 8 come the fixes from the owner's first real run, in seven parts ([0088](docs/decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), owner, 2026-12-29; amends 0068, 0072, 0077 and 0086): part 1
  [feature 0049](docs/features/0049-leave-it-and-come-back.md) is built (2026-12-29; reviewer PASS WITH COMMENTS and infosec APPROVED WITH EXCEPTION, R-102, 2026-12-29) and part 2 [feature 0050](docs/features/0050-see-the-changes.md) is built (2026-12-30; reviewer PASS WITH COMMENTS, fixed, and infosec APPROVED); part 3, a check that covers the projects of a repository, is built (2026-12-30; reviewer PASS WITH COMMENTS and infosec APPROVED WITH COMMENTS, fixed; R-082 (6) accepted by the owner, 2026-12-30) ([0089](docs/decisions/0089-a-check-covers-the-projects-of-a-repository.md), owner, 2026-12-30, security exception; amends 0074 and 0069; [feature 0051](docs/features/0051-a-check-that-covers-the-project.md)); part 4, fewer wasted commands, is built (2026-12-30; reviewer PASS WITH COMMENTS, fixed, and infosec APPROVED WITH EXCEPTION, R-108, accepted by the owner, 2026-12-30): the thread's agents share a `/tmp` that is kept until the thread is deleted or Saffron starts again, while checks, `run` steps and runs with the network start with an empty one, and git that only reads may stand in a list of plain commands ([0091](docs/decisions/0091-a-threads-tmp-is-kept-and-plain-git-may-stand-in-a-list.md), owner, security exception; amends 0038, 0040, 0059 and 0030; [feature 0055](docs/features/0055-fewer-wasted-commands.md)). The read check on approval cards goes (security exception, R-102); no containers for now (issue #106).
- A stray file in the CLI preflight canary is named and, if only plain files were added, can be allowed per pin and
  exact file set, not Blocked; amends 0020 ([0060](docs/decisions/0060-a-stray-file-in-the-canary-is-not-blocked.md),
  [feature 0017](docs/features/0017-the-canary-names-a-stray-file.md); R-068 accepted by the owner, 2026-12-10).

## Open

- Offering the subscription-token path in a public build: deferred by the owner (R-006).
- Slice 2's decisions: the owner answered the review on 2026-12-03
  ([owner-review-2026-12-03](docs/decisions/owner-review-2026-12-03.md#answers-2026-12-03)); the rest
  are accepted on record ([0042](docs/decisions/0042-what-comes-to-the-owner.md)). Follow-ups for Claude:
  all built: hiding the main `.git/config`, `/mnt`, `/media` and `/srv` from commands (R-054), the CLI
  checks on contract 9 (R-055), the build channel ([0044](docs/decisions/0044-build-channel.md)), the git
  version warning ([0045](docs/decisions/0045-git-older-than-2-35-2-asks.md), R-051), and the Ubuntu 24.04
  AppArmor profile and one-time notice ([0046](docs/decisions/0046-apparmor-profile-for-bwrap-and-the-notice.md),
  R-056; not yet proven on a 24.04 machine).
- From the design pass, not confirmed: the missed-run policy for schedules, where
  Schedules sits in the navigation, and the design gaps DQ-1 to DQ-11 in the plan's
  section 14.

## Rules that hold from the start

- C# with nullable reference types on and warnings as errors. No `dynamic` without a
  comment saying why. Every project is AOT-compatible: compiled bindings,
  source-generated JSON, regex and logging.
- There is no web view. The one allowed exception is the shell tab if spike S7 fails
  ([0013](docs/decisions/0013-terminal.md)); JavaScript there follows the typescript
  overlay.
- UI code (pages, views, view models, components) never touches the filesystem, git,
  child processes or the network directly. `Saffron.UI` references `Saffron.Contracts`
  only; the build fails otherwise.
- Nothing but applying batched view-state deltas runs on the UI thread.
- A provider adapter is the only place a vendor SDK, CLI flag or model id may appear.
- Never log a token, a credential, an email body or a terminal's contents; nor task
  text, tool input or output, or file contents.
- In Claude Code, do not `cd`. Use absolute paths: `git -C <repo>`,
  `dotnet build <path>`, `dotnet test <path>`.
- Build in slices that each end in something that runs. First slice: the app shell
  (rail, side panel, empty thread) and one single-agent thread streaming against a
  Claude token, with the event log underneath.

## Overrides of the shared rules

Full table and reasons: [0014](docs/decisions/0014-tool-choices-and-rule-overrides.md).

- Tools: Serilog, xUnit, NSubstitute, Shouldly (not FluentAssertions).
- Tests run the engine against a real SQLite file and a fake provider; there is no
  `WebApplicationFactory` or Testcontainers.
- Logs are configured in code. The correlation fields are `threadId`, `runId` and
  `stepExecutionId`. 14 daily files.
- Migrations are numbered SQL scripts; a copy of the database taken first is the rollback.
- The 5 s HTTP timeout holds for ordinary calls. A model stream has a connect timeout
  and an idle timeout.
- Visual regression against the frames is required evidence for UI work, not a
  "snapshot test". The design check uses the 1440x900 design size and the minimum
  window size, not 375/768/1440 px or a 320 px reflow. Accessibility is checked
  through MAUI semantic properties and keyboard operation.
- Where the shared agent files speak of controllers, API clients, `npm`, `.env` files
  or web markup, apply the intent to a local desktop app.

## Process

- The plan is approved. A change to it goes in `docs/decisions/` as a short record,
  with one line here.
- Manual checks of the app run as `scripts/fidelity/check-live.sh`, by hand
  ([0043](docs/decisions/0043-live-checks-and-the-nightly-run.md)). The nightly run is parked; it returns as a
  GitHub Actions job on the owner's self-hosted runner ([0047](docs/decisions/0047-park-the-nightly-run.md)).
- Only three kinds of decision go to the owner: security exceptions, changes to a settled
  decision, and user-visible behaviour or data leaving the machine. Everything else is decided
  and recorded "accepted on record" ([0042](docs/decisions/0042-what-comes-to-the-owner.md)).
- Build work goes through the `create-feature` cycle: the `developer` agent implements test first, then the `reviewer` and
  `infosec` agents review, and `decision-log` records the decisions. The main session plans the part (its ADR and feature
  brief) and orchestrates; it does not write a part's production code itself (Gareth Hughes, 2026-12-07). Step 6 differs
  here: commits go straight to `main`, with no branch or pull request (the owner's standing choice).
- Keep this file small. Detail belongs in `docs/`, with a link from here.
- Proposals go in `docs/proposals/NNNN-title.md`, feature briefs in `docs/features/`,
  UI design plans in `docs/design/` beside the handoff.
- Process documents: `docs/corrections-log.md`, `docs/risk-register.md`,
  `docs/privacy/` (rules in `.claude/RULES.md`).

| Setting | Value |
|---|---|
| CI on pull requests | GitHub Actions, `.github/workflows/ci.yml`, on every pull request and push to `main`: the Linux and Semgrep jobs ([docs/ci.md](docs/ci.md)). The Windows and macOS jobs are off: decided by Gareth Hughes, 2026-12-03, "Disable the mac and windows builds for now". A pull request whose run is not green carries a local report of the commands below |
| Commands run before a PR | With `R` the repository path: `dotnet restore $R/Saffron.slnx --locked-mode`, `dotnet build $R/Saffron.slnx --no-restore` (warnings are errors), `dotnet test --solution $R/Saffron.slnx --no-build`, `dotnet format $R/Saffron.slnx --verify-no-changes --no-restore`, `node --test $R/scripts/__tests__/privacy-screening.test.mjs`, and for UI work `$R/scripts/fidelity/check-geometry.sh <empty dir>` |
| Issue tracking | GitHub issues (no Jira) |
| Privacy adoption point | Feature docs and proposals from 0001 |
| Privacy and risk decisions | Gareth Hughes |
| Privacy guard | `scripts/__tests__/privacy-screening.test.mjs` (name the file; a directory argument fails on current Node) |
| Data classes | `public` / `internal` / `confidential` / `pii` |
| Changelog | `CHANGELOG.md`, 300 characters per entry |

## Posture

Runs entirely on the user's machine: no cloud, IaC or hosted backend. No telemetry.
Local logs in the app-data folder, 14 daily files. No compliance framework. Releases on
GitHub for Linux, macOS and Windows, unsigned; signing is not planned
([0009](docs/decisions/0009-packaging-and-updates.md)). Detail:
`docs/engineering-posture.md`.

## Not set up yet

- CI's Windows and macOS jobs are off (owner, 2026-12-03); `src/Saffron.App` built once on Windows, and on Mac Catalyst
  locally, Apple silicon only (2026-12-29, [feature 0052](docs/features/0052-the-mac-head-on-main.md): the shell runs; keychain, folder picker and file identity are still stubs); both of its lockfiles are committed ([docs/ci.md](docs/ci.md)).
- The fidelity suite compares element boxes only; colour sampling and the pixel diff
  ([0015](docs/decisions/0015-design-fidelity.md)) are not built.
- .NET SDK 11 on every dev machine and CI image; the `maui` workload on macOS and
  Windows only.
- Native AOT needs clang (or gcc) and zlib headers.
- Commands need `bubblewrap` and `libseccomp2` on Linux ([docs/ci.md](docs/ci.md)); no root or AppArmor change.

## Where code goes

- `src/Saffron.UI` references `Saffron.Contracts` only. Three guards hold it: a build
  error in its project file, `BannedSymbols.txt`, and `tests/Saffron.Architecture.Tests`.
- `src/Saffron.Git` (references `Saffron.Core` only) is the only place git arguments appear
  (feature 0004, D-6); `GitArgumentsTests` holds it.
- A thread's snapshots live only in `<data>/snapshots/<thread>/` (Saffron's own store; nothing of
  a snapshot is written into a user's repository). Snapshot and diff logic is `src/Saffron.Git` (git)
  and `src/Saffron.Core/Changes` (engine)
  ([0031](docs/decisions/0031-snapshots-live-in-saffrons-own-store-per-thread.md), accepted by the owner 2026-12-03).
- Colour comes only from `src/Saffron.UI/Design/Generated` (built from `tokens.css` by
  `tools/Saffron.Tokens.Generator`), sizes only from `Metrics`, fonts only from
  `TextStyles`. A raw colour in C# or XAML fails the build.
- GTK4 backend workarounds live in `src/Saffron.Platform.Linux`, one named file per gap
  ([its README](src/Saffron.Platform.Linux/README.md)); the heads are the composition
  roots and the only projects that see both UI and platform code.
- The app icon comes only from `docs/design/icon/saffron-icon-dark.svg`, through
  `scripts/assets/generate-linux-icons.py`; its outputs are never edited by hand. The app
  never writes a desktop entry itself; `scripts/dev/install-desktop-entry.sh` gives a dev
  build one.
- A button with content is a `ContentButton`. Its hover, pressed, focus and disabled
  looks follow the designer's states table (`ButtonStates`, delta 2026-12-01 item 1); a
  variant whose content draws its own fill swaps it from `ContentButton.PointerState`.
- `src/Saffron.Yaml` (references `Saffron.Core` only) is the only place YamlDotNet appears; Core reads agent and skill
  files through its `IYamlReader` (feature 0007).
- `src/Saffron.Mcp` (references `Saffron.Core` only) is the only place the MCP client library appears: a connection's
  server as a process, and its tools and calls behind Core's `IConnectionServers`; `ConnectionPlacementTests` holds it (feature 0039).
- `src/Saffron.Terminal` (references `Saffron.Core` only) is the only place XTerm.NET appears: a shell's screen, queues and prompt; `TerminalPlacementTests` holds it. The shell's process is
  `Saffron.Platform.Linux/Shells`, what GTK draws `Saffron.Platform.Linux/Terminal`, the drawer and its tabs `Saffron.UI/Terminal` (features 0044 and 0045).
- `src/Saffron.Sandbox` (references `Saffron.Core` only) is the only place bwrap arguments and seccomp rules appear;
  `SandboxPlacementTests` holds it. Core's `Commands` runs a command through `ICommandSandbox`.
- Every per-install name (data folder, `~/.saffron`, keychain service, app id, socket folder, worktree lock and branch
  prefix, window title) comes from `Saffron.Contracts.Hosting.AppIdentity`, built from the channel
  (`-p:SaffronChannel=`; Release `saffron`, otherwise `saffron-dev`) ([0044](docs/decisions/0044-build-channel.md)).
- `packaging/linux/` holds what the `.deb` adds: the AppArmor profile for bwrap and its postinst and postrm
  ([0046](docs/decisions/0046-apparmor-profile-for-bwrap-and-the-notice.md), its README).
- A dialog is a `DialogRequest` shown through `DialogPresenter`, drawn in the window; a
  chip list is a `Popover` (both in `src/Saffron.UI/Controls`).
