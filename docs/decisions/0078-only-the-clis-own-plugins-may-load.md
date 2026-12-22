# 0078 — Only the CLI's own plugins may load, and the canary plants two

**Date:** 2026-12-22
**Status:** Accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)): it tightens a security check and changes no
settled decision.
**Decided by:** the developer agent, from issue #38 (found in the infosec review of feature 0029)
**Amends:** [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) (the `init` check; spawn contract 12) and
[0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) (points 11 and 12: the canary's plants and its positive control)
**Privacy:** nothing new is kept or sent. The log names at most 20 plugins and their total, each name made safe and cut,
never a path or a source.
**Risks:** R-021 extended; no new row

## Context

A Claude Code plugin can bring hooks, MCP servers, skills and agents. The `init` check refused one plugin by name, the built-in
telemetry one (R-015), and read nothing but names, so a plugin of the user's or of a project would have passed it. None loads
today: with Saffron's flags and a config folder of its own, the CLI lists only its built-in plugins (issue #38). Nothing would
have said so if a later version changed that, and the isolation canary planted no plugin.

## Options Considered

- **A. Accept only plugins that say they are built in (chosen).** Every entry of `init.plugins` carries `path` and `source`; a
  built-in one has `builtin` and `<name>@builtin`. A new built-in plugin in a later CLI needs no change here.
- **B. A list of the built-in names.** Every CLI version that adds one would be refused: 2.1.332 lists three under the contract,
  2.1.355 six. And a name says nothing of where a plugin came from.

## Decision

1. **The `init` check refuses any plugin not shown to be the CLI's own.** An entry passes only when `path` is exactly `builtin`
   and `source` is exactly its own name followed by `@builtin`. A field that is missing or not a string, or a list that cannot be
   read in full, fails. `cc-plugin-telemetry` stays refused though it is built in. The failure is the existing one: `init_plugins`.
2. **It holds for every process that is given a message:** turns, the title call, and commit and pull request drafts, which all
   run through the adapter's one turn path, and the preflight's three runs. The `--version` probe is not checked: it is given no
   message and no token, and writes no `init`.
3. **The canary plants two plugins**, each with a `SessionStart` hook that leaves a mark of its own: one listed by a marketplace
   folder in the project, named and enabled by the uncommitted `settings.local.json`; one under `.claude/skills`, which the CLI
   finds with no settings. A mark is the `hook` signal, as for a project's hooks. A planted plugin in `init` is a new signal,
   `preflight_isolation_plugin`, so a plugin that loads while its hook is off still blocks the version.
4. **The two canary runs trust the canary's folders.** The CLI uses a repository's marketplace and a plugin in its skills folder
   only when the folder is marked trusted in its config folder, and `-p` does not count. Saffron never marks one, so without the
   mark these plants could not load whatever the flags did, and would prove nothing. The mark is written only in the canary runs'
   own config folders, which are deleted with them. It makes the canary stricter than a real turn.
5. **`SpawnContract.Version` is 12**, by its own rule: any change to the `init` check raises it. A preflight stored under 11
   counts as not run.

## Evidence

The real canary planted by `CanaryProject`, no credential, a throwaway home and config folder, in the checkout and in the worktree.
Run on 2.1.355 and on each version in `TestedVersions`: 2.1.332, 2.1.334 and 2.1.335, whose `linux-x64` packages came from the npm
registry, checked against its published SHA-512, with nothing installed. All four gave the same in both folders:

| Run | Planted plugins in `init` | Their hooks ran |
|---|---|---|
| Isolation flags removed, folder trusted | both | both |
| Isolation flags removed, folder not trusted | none | no |
| Only `disableAllHooks` | both | no |
| Every flag but `disableAllHooks` | none | no |
| Every flag | none | no |

So the empty settings sources and `disableAllHooks` each stop them alone. These runs offered no tools; the full contract, bridge
included, is what Saffron's own preflight runs, and it passes on all four.

| CLI | Built-in plugins in `init` under the flags | Each with `path` and `source` |
|---|---|---|
| 2.1.332 | 3 | yes |
| 2.1.334 | 4 | yes |
| 2.1.335 | 4 | yes |
| 2.1.355 | 6 | yes |

2.1.333, 2.1.347, 2.1.353 and 2.1.354 report both fields too. With a relative marketplace path 2.1.355 listed the plugin but did not
run its hook at start, so the path planted is absolute.

## Consequences

- **Positive:** a CLI that begins to load the user's or a project's plugins is refused by its preflight before a user's message
  reaches it, and by every later `init`.
- **Negative:** each pin's preflight runs once more after the update, about a second, with nothing to press. A CLI that dropped or
  renamed either field would be refused until Saffron was changed.
- **Not covered: a route the canary does not plant.** A plugin that is listed in `init` but was loaded some other way can run its
  `SessionStart` hook, as the user and outside Saffron's sandbox, before Saffron reads `init` and refuses the turn, if
  `disableAllHooks` did not stop it (R-021, R-036). The same holds for a plugin's code modules: the CLI's documentation says
  `disableAllHooks` stops them; if it did not, only the plugin being listed would catch them, and the canary plants none.
- **Not covered: plugins synced from a claude.ai account.** The preflight has no token, so it cannot see one. The CLI's documentation
  says none is downloaded or loaded when the token comes from `CLAUDE_CODE_OAUTH_TOKEN`, when `--setting-sources` leaves out `user`, or
  with `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC` set, and all three hold for Saffron's, so this matters only if a later CLI changes; a turn's own `init` check would then refuse it, after the fact as above.
- **Not covered, in general:** the `init` check still comes after the message is handed over (R-021); the preflight is what comes
  before it. The canary proves only the two ways of loading it plants (R-036), and only while the CLI honours the trust mark of point 4: the
  positive control above is by hand, and joins M-C5 in [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) point 12 for
  each version added to `TestedVersions`.
