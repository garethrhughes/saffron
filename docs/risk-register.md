# Risk Register

Risks the product owner has **accepted, deferred or not yet treated**, in one place. A
finding that is fixed does not belong here; a finding that is left open on purpose does,
with who decided and when to look again
([`RULES.md#risk-register`](https://github.com/garethrhughes/skills/blob/main/RULES.md#risk-register)).

Likelihood and impact: Low / Medium / High. Status: *Accepted*, *Deferred* (to a named
release) or *Open*, with the owner's words and the date; keep earlier statuses after
"Earlier:". IDs are `R-NNN` (three digits, the next free one), never reused.

| ID | Risk | Likelihood | Impact | Owner | Mitigation / treatment | Status | Raised | Review |
|---|---|---|---|---|---|---|---|---|
| R-001 | The Linux build depends on the MAUI GTK4 backend in `dotnet/maui-labs`, which Microsoft calls experimental and not officially supported: breaking changes between releases, missing or buggy controls, or the project stopping | Medium | High | Gareth Hughes | Check the renderer and terminal choices on GTK4 before the first slice; pin backend package versions; keep UI code off GTK-specific APIs ([0002](decisions/0002-maui-desktop-shell.md)) | Accepted: "I want to use MAUI instead of electron" (2026-11-30) | 2026-11-30 | Each .NET MAUI major release |

## Closed

| ID | Risk | Closed by | Date |
|---|---|---|---|
