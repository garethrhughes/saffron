# 0018 — Slice 0: where the skeleton departs from the plan

**Date:** 2026-11-30
**Status:** Accepted on record (ADR 0042), 2026-12-03. Earlier: Proposed. Each point was decided by the developer agent while building slice 0 and is
**pending review** by Gareth Hughes. Nothing here has his answer yet.
**Amends / Supersedes:** if accepted, amends the project table in
[proposal 0001 §3](../proposals/0001-architecture-plan.md#3-system-shape), the generated files named in
[§5](../proposals/0001-architecture-plan.md#5-design-fidelity) and
[0015](0015-design-fidelity.md), and the tools line of
[0014](0014-tool-choices-and-rule-overrides.md).
**Privacy:** screening all No (build structure and tooling; the log file is PIA 0001's) ·
**Risks:** R-001, R-016

## Context

The plan was written without a shell. Building the skeleton on .NET SDK 11.0.100, MAUI 11.0.10 and the
GTK4 backend 0.1.0-preview.16 showed six places where the plan's instruction was wrong, impossible, or
would have cost more than the nearest sound alternative.

## Decision

> 1. **`Saffron.Platform.Linux` is its own project.** The plan puts per-OS code in `Saffron.Platform`.
>    GTK code needs the GTK4 backend package; a package reference that depends on the build OS would give
>    the committed lockfile two different contents, and an unconditional one would put GTK packages and
>    their build targets into the Windows and Mac Catalyst head. `Saffron.Platform` keeps what is the same
>    code everywhere (app-data paths, log files, launch options).
> 2. **Theme dictionaries are generated C#, not XAML** (`Theme.Dark.g.cs`, not `Theme.Dark.xaml`).
>    MAUI 11 compiles XAML to C# with a source generator, so a XAML dictionary of colour literals becomes
>    `Color` constructor calls, which the banned-API guard in `Saffron.UI` rejects, as it should. The
>    dictionaries still hold one entry per role under the same keys and are swapped the same way; their
>    values are the generated palette's. The same mechanism means a raw colour written in any XAML file
>    fails the build, which the plan had only as a test.
> 3. **Generated files are committed**, and the build regenerates them when `tokens.css` or the generator
>    changes. A test fails if they are stale. A fresh clone builds with no ordering between projects.
> 4. **Tests run on xUnit v3 with Microsoft.Testing.Platform** (`global.json`), because the .NET 11 SDK
>    no longer runs xUnit v3's default packages through VSTest. `dotnet test` therefore takes `--solution`
>    or `--project`. The platform's telemetry extension is removed from every test project.
>    NSubstitute is not referenced yet: nothing needed a mock.
> 5. **Two small projects the table does not list:** `tools/Saffron.Fidelity.Compare` (the element-box
>    comparison, in C# so CI needs no Python) and `tests/Saffron.Testing` (shared test helpers).
> 6. **Options are validated in code with defaults in code;** there is no embedded `appsettings.json`
>    yet. [0014](0014-tool-choices-and-rule-overrides.md) says "embedded defaults bound to validated
>    options". There is one options class and no value that differs from its default, and binding it from
>    JSON would add two configuration packages. The validation is source-generated and runs before the
>    first log line.

Not built in slice 0, each waiting for the slice that first needs it: `Saffron.Storage.Sqlite`,
`Saffron.Providers.ClaudeCode` (slice 1), `Saffron.Git`, `Saffron.Mcp`, `Saffron.Bridge` (slice 2),
`Saffron.Terminal` (slice 7), `Saffron.Providers.Anthropic` (slice 12).

## Options Considered

- **A — As above.**
- **B — Follow the plan's wording**: one `Saffron.Platform` with conditional GTK references, XAML theme
  dictionaries with the banned-API analyzer switched off for generated XAML, VSTest. Each needs an
  exemption or a workaround that the alternative does not.

## Consequences

- **Positive:** one deterministic lockfile per project; "never a raw hex" is a build error in C# and in
  XAML; no test telemetry.
- **Negative / trade-offs:** one more project than the table; the plan's file names for the theme
  dictionaries are out of date.
- **Risks:** R-016. The Windows and Mac Catalyst head has not been built, so point 1's claim that it stays
  free of GTK packages is checked by a test on the project files, not by a build.

## Related Decisions

- [0003](0003-native-maui-xaml-renderer.md), [0014](0014-tool-choices-and-rule-overrides.md),
  [0015](0015-design-fidelity.md)
