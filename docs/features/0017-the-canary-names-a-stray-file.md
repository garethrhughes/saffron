# 0017 — The canary names a stray file, and a stray file can be allowed

**Date:** 2026-12-10
**Status:** Built 2026-12-10 (f5b584f); ADR 0060 and R-068 accepted by the owner, 2026-12-10. Decisions: [ADR 0060](../decisions/0060-a-stray-file-in-the-canary-is-not-blocked.md).
**Source:** Gareth Hughes, 2026-12-10: CLI 2.1.340 shown Blocked ("would load a project's Claude files") on a standard
install; approved "Yes please" to the three changes below.
**Related proposal:** None: a change inside the Claude Code adapter's preflight and the provider card.

## Summary

The preflight canary's `preflight_isolation_wrote_files` signal says which file differs. The card shows a new state,
Unexpected file, naming it, instead of Blocked with a sentence about loading project files, and offers "Use this
version anyway" for that pin, which waives only that signal.

## Background / Motivation

See ADR 0060, Context. Log line from the owner's machine (2026-12-09 22:59): `Isolation canary: failed, signal
preflight_isolation_wrote_files`, then `Trust: Blocked`. Code: `Preflight.RunCanaryProcessAsync`
(`src/Saffron.Providers.ClaudeCode/Runtime/Preflight.cs`, `SameTree` at the end), `ClaudeCodeProvider.PreflightBlocks`
(any `preflight_isolation_` prefix), `ProviderSettingsService.FailedTrust`, `RunSentences.ForRuntime`.

## Scope

**In scope**
- The canary's tree comparison returns the first difference (relative path, added/changed/removed), deterministically
  (ordinal order). Logged through a `[LoggerMessage]` with the relative path and kind only.
- `PreflightResult` / the stored preflight outcome carry that detail; it survives a restart like the code does.
- `PreflightBlocks` no longer covers `wrote_files`. A new `RuntimeTrust` value (Unexpected file) and its card
  sentence, with the path shown safely (hidden characters drawn visibly, as elsewhere; capped length).
- "Use this version anyway" on that state: recorded per pin, separate from the untested allowance; while set, a
  preflight whose only failure is `wrote_files` passes; every other signal still fails it. A new pin clears it.
- Turns honour it the same way the untested allowance reaches the provider (`RuntimeApproval`, `ThreadEngine`), if the
  provider re-checks at spawn.

**Out of scope**
- Adding 2.1.340's file to `CliLeftovers` (needs the name first; a follow-up once the owner presses Check again).
- Adding 2.1.337 to 2.1.340 to the tested versions.
- The design frame: the state reuses the Untested row's layout and the warn ghost button (DQ-29); no new geometry.

## Acceptance Criteria

- **AC-1** Given a canary run where the CLI adds a file not in `CliLeftovers`, when the preflight finishes, then the code
  is `preflight_isolation_wrote_files` and the result carries that file's path relative to the canary root and "added";
  likewise "changed" and "removed" for those cases.
- **AC-2** Given that result, then the log line names the relative path and kind and nothing else of the file.
- **AC-3** Given that result, then the card's trust is Unexpected file, not Blocked, its sentence names the path, and it
  offers Use this version anyway and Check again.
- **AC-4** Given any other `preflight_isolation_*` code, then the card is Blocked as before.
- **AC-5** Given the user chose Use this version anyway on Unexpected file, when the preflight runs again for that pin and
  the only failure is a stray file, then it passes; when a load signal fires, it is Blocked.
- **AC-6** Given that allowance, when the pin changes (another version, or the file changes), then the allowance is gone.
- **AC-7** Given the stored outcome with its detail, when the app restarts, then the card shows the same state and path.
- **AC-8** A path with control or bidi characters is shown with them drawn visibly; a long path is capped.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The new field is a path in Saffron's own temporary canary folder, relative to it, naming a file the CLI chose; it holds nothing of the user's or a project's. It is logged and stored with the existing runtime setting |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The path is shown on the user's own Providers card only |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | It is replaced with the rest of the runtime setting at each resolution, as the preflight code is |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The preflight runs as before, with no token; nothing new is sent |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** No PIA: no new data class; nothing leaves the machine. Data inventory: the pinned CLI's row and the log row
name the new field, the allowance and log ids 4026 and 1027.

## Decisions

ADR 0060. Risk R-068.

Taken while building (accepted on record, ADR 0042):

- **D-1** A stray file in run A no longer ends the canary: run B (the worktree, with git) still runs, against the tree as run
  A left it, so the allowance never waives an unchecked run. A load signal in either run is the result; otherwise the
  first stray file (run A's before run B's) is named. `WorktreeIsolationChecked` may be true with the stray-file code.
- **D-2** Core learns the code from the adapter through `IProvider.PreflightLeftUnexpectedFile`, as it learns Blocked
  through `PreflightBlocks`; no adapter code is named in Core.
- **D-3** The stored outcome is the JSON `provider.<id>.runtime` setting, not a table: the detail (`preflight_stray`: the
  paths kept, their count, the set's fingerprint) and the allowance (`allowed_stray`: the fingerprint allowed) are two
  more optional fields, so no migration. A setting stored before reads as no files and no allowance.
- **D-4** Use this version anyway on Unexpected file records the allowance and does not rerun the preflight: the stored
  result already shows every other check held for this pin and contract. The stored result stays Failed with its code
  and is read as Trusted while the allowance holds, so a contract change reruns it and judges it afresh.
- **D-5** Replaced by D-11 (review round 1).
- **D-6** Replaced by D-14 (review round 1).
- **D-7** The log line (event 4026) carries the relative path and the change kind (`Added`, `Changed`, `Removed`); the
  path is Saffron's own temporary canary folder's, relative, so no absolute or home path is logged. Amended by D-13.
- **D-8** A turn does not re-run the canary at spawn, so nothing new reaches the provider: Core's approval (Trusted) is
  what lets a turn run the pin; `RuntimeUntestedAllowed` is unchanged.

Review round 1 (reviewer BLOCK, infosec REQUIRES CHANGES; each stricter than what was built, so decided on record):

- **D-9** Only added files are waivable. A planted file changed or removed is `preflight_isolation_changed_files`; a file
  added in, or named as, a `.git` folder anywhere in the canary is `preflight_isolation_wrote_git`. Both are under the
  isolation prefix, so Blocked with the existing sentence. Any blocking difference, in either run, wins over added files.
- **D-10** The result carries every added file (both runs together), distinct and in ordinal order: the first 20 are kept,
  with the count of all (`PreflightStrayFiles`). The card names the first and says "and N more".
- **D-11** (replaces D-5) The allowance is tied to the pin and to the exact set of added files the user was shown: the
  stored `allowed_stray` is the set's fingerprint (lower-case hex SHA-256 of the count and every path, each ended by a NUL,
  over the whole list, not only the 20 kept). A later preflight of that pin with the same set passes; another set is
  Unexpected file again and needs a new click. The stored `preflight_stray` (paths kept, count, fingerprint) redraws the
  card after a restart. The fingerprint covers the paths only, not the files' contents: the user was shown names, never
  contents, so the same names with other contents are the set they allowed (reviewer suggestion, round 2). A stored
  `allowed_stray` that is not the recorded set's fingerprint (edited by hand) trusts nothing.
- **D-12** The allowance is cleared whenever a recorded preflight of that pin is anything but that same set: another set,
  any other failure (infosec L-1), or a pass. Going back to an earlier set does not bring an old allowance back.
- **D-13** Every kept difference of a run (up to 20) is logged in event 4026 as "a file differs (i of n), path, kind", the
  path through `ShownPaths.Of` (infosec L-2). `ShownPaths` is a new public class in `Saffron.Core.Text` beside
  `HiddenCharacters`, so the adapter uses the one rule rather than a copy; the diff's path cut now uses its middle cut.
- **D-14** (replaces D-6) The card's path is made safe by the same rule and, past 120 UTF-16 units, cut in its middle around
  one "…" so the first folder and the file's name both show, as the diff cuts a path (R-050, infosec L-3). The sentence
  sets it off in straight double quotes, as the import sentence sets off "In Saffron".
- **D-15** A code the adapter calls blocking is never waived, even one it also calls an unexpected file; the card shows
  Blocked (reviewer Minor). `WorktreeIsolationChecked` comes from run B having run to its end, not from git being there
  (reviewer Minor; no change in behaviour today, as a run B that cannot start returns a failing code).
- **D-16** Unexpected file has its own button and command (drawn as the Untested one, one or neither shows), and the command
  hands back the set the card showed; the engine allows nothing unless that is still its set. A card that changes between
  draw and click cannot grant the other allowance, nor another set (reviewer suggestion).

- **D-17** An added entry that is not a regular file or a folder (a symbolic link, to a file or a folder; a FIFO, socket or
  device) or whose identity cannot be read is `preflight_isolation_wrote_link`, under the isolation prefix: Blocked. What
  an entry is comes from the identity reader (statx, which does not follow a link) before anything is opened, so a FIFO is
  never waited on; the canary walk (`CanaryProject.Tree`, and `HasFileNamed`) no longer goes into a linked folder, which
  .NET's own recursive walk did. Where a supported reader finds nothing at a path, the walk's own view is used (corrected
  by D-22).
- **D-18** (reviewer Minor 2, decided stricter, on record) A file added under, or as, a `.claude` or `.saffron` folder
  anywhere in the canary is `preflight_isolation_wrote_definitions`, under the isolation prefix: Blocked, not waivable.
  The user's own tools read those folders later, so nothing left there is allowed. A blocking result's code comes from its
  first blocking file in ordinal order.
- **D-19** (infosec I-a) The folder names `.git`, `.claude` and `.saffron` are compared without case, as a case-insensitive
  file system or tool would match them: `sub/.GIT/config` is `wrote_git`, `sub/.Claude/settings.json` `wrote_definitions`.
- **D-20** A blocking result carries its blocking files (every one, in ordinal order, 20 kept with the count, stray files
  left out) in `PreflightResult.Stray`, and the engine stores them in `preflight_stray` for any failed check, so a Blocked
  card for `changed_files`, `wrote_git`, `wrote_link` or `wrote_definitions` names the first file the same safe way and
  survives a restart. Its sentence: "In its test run this version changed or added files Saffron doesn't allow: "<path>"
  [and N more]. Install a different version, then Check again." (no new geometry: the same sentence slot). A Blocked card
  offers nothing to allow; the allowance is only ever for an Unexpected file check (`allowed_stray` is kept only for one).
  A load signal (hooks, instructions and the rest) names no files and keeps its sentence. The field keeps its name
  `preflight_stray`, so no stored setting changes shape.
- **D-21** D-12 holds for a pass: a pass of the pin clears the allowance, and the same set after it is Unexpected file
  again with nothing allowed (reviewer Minor 1, now tested).
- **D-22** (infosec L-a, L-b) `CanaryProject.Tree` refuses an identity reader that is not supported, before walking
  anything (`NotSupportedException`), so no entry is opened unchecked and none is missed. In the adapter that path is not
  reached: without a reader the pin is refused as `refused_unsupported_platform` before any canary starts, and a refusal is
  not waivable. No new code was added for it, as it would be unreachable.
- **D-23** (infosec L-c, decided stricter, on record) `wrote_definitions` also covers any added path with a part named,
  without case, `.vscode`, `CLAUDE.md`, `CLAUDE.local.md`, `.mcp.json` or `.envrc`, anywhere in the canary: files and
  folders other tools load on their own. The waivable test rows use neutral names.
- **D-24** (reviewer suggestion) A Blocked or Unexpected file card names the stored files only when the code it shows is
  the stored preflight's own code. A refusal at spawn (another code) shows Blocked with no file named, as those files
  belong to another check.

## Tests (AC traceability)

| AC | Tests |
|---|---|
| AC-1 | `PreflightCanaryTests` (adapter): `A_file_the_run_added_fails_as_wrote_files_and_is_named`, `Every_stray_file_is_named_in_ordinal_order`, `Past_twenty_stray_files_the_first_twenty_are_kept_with_the_count`, `A_stray_file_in_the_worktree_run_alone_is_named_there`, `The_stray_files_of_both_runs_are_named_together`, `With_git_a_stray_file_in_the_checkout_run_still_runs_the_worktree_run`, `A_load_signal_after_a_stray_file_wins`; Core: `PreflightStrayFilesTests` |
| AC-2 | `PreflightCanaryTests.Each_stray_file_is_logged_with_its_relative_path_and_kind_only`, `A_logged_path_is_made_safe_and_capped` |
| AC-3 | `UnexpectedFileTests.A_stray_file_is_unexpected_file_naming_it_not_blocked`, `With_several_stray_files_the_card_names_the_first_and_counts_the_rest`, `A_stray_file_code_with_no_files_named_cannot_be_allowed` (engine, real SQLite, fake provider); `PartsTests.Only_the_canarys_stray_file_signal_is_an_unexpected_file`; UI: `ProviderRuntimeRowTests.An_unexpected_file_names_the_file_and_says_nothing_of_the_projects_loaded`, `With_more_files_the_sentence_counts_them`, `Use_this_version_anyway_on_an_unexpected_file_is_its_own_button`, `Use_this_version_anyway_on_an_unexpected_file_asks_for_that_set`, `The_untested_button_never_asks_for_the_stray_file_allowance`, the header and Check again rows |
| AC-4 | `PartsTests.Only_an_isolation_failure_blocks` (every isolation code, the two new ones included); `PreflightCanaryTests.A_planted_file_the_run_changed_blocks_as_changed_files`, `A_planted_file_the_run_removed_blocks_as_changed_files`, `A_file_added_under_a_git_folder_blocks_as_wrote_git`, `With_git_a_file_added_to_the_repositorys_git_folder_blocks`, `A_blocking_difference_wins_over_stray_files`, `A_changed_file_in_the_worktree_run_after_a_stray_file_blocks`, `An_added_link_blocks_as_wrote_link` (to a file; to a folder, not walked), `An_added_named_pipe_blocks_as_wrote_link_without_being_opened`, `An_added_entry_that_cannot_be_looked_at_blocks`, `An_added_link_wins_over_stray_files`; `UnexpectedFileTests.A_blocking_code_is_still_blocked_with_no_file_named`, `Allowing_an_unexpected_file_is_refused_in_another_state`, `A_code_the_adapter_also_calls_blocking_is_never_waived`; `RuntimePinTests.A_preflight_the_adapter_calls_blocking_shows_blocked_with_no_allowance` |
| AC-5 | `UnexpectedFileTests.Use_this_version_anyway_on_an_unexpected_file_trusts_that_pin`, `With_the_allowance_the_same_set_later_passes`, `With_the_allowance_another_set_needs_a_new_click`, `With_the_allowance_a_load_signal_blocks_and_clears_it`, `With_the_allowance_another_failure_still_fails_and_clears_it`, `Allowing_a_set_that_is_not_the_one_on_record_allows_nothing`, `An_untested_pin_with_a_stray_file_needs_both_allowances`; `WorktreeIsolationTests.An_allowed_stray_file_whose_canary_ran_the_worktree_run_needs_no_second_preflight` |
| AC-6 | `UnexpectedFileTests.A_new_pin_starts_without_the_allowance` (another version; the same version in a changed file) |
| AC-7 | `UnexpectedFileTests.After_a_restart_the_card_shows_the_same_state_and_files`, `After_a_restart_the_allowance_still_holds` |
| D-18, D-19 | `PreflightCanaryTests.A_file_added_under_a_definitions_folder_blocks_as_wrote_definitions` (`.claude`, `.saffron`, `.Claude`, `.SAFFRON` rows), `A_file_added_under_a_git_folder_blocks_as_wrote_git` (`.GIT` row); `PartsTests` `wrote_definitions` rows |
| D-23 | `PreflightCanaryTests.A_file_added_under_a_definitions_folder_blocks_as_wrote_definitions`, rows `notes/CLAUDE.md`, `notes/claude.LOCAL.md`, `notes/.MCP.json`, `notes/.envrc`, `.vscode/settings.json`, `sub/.VSCode/tasks.json` |
| D-24 | `RuntimePinTests.A_blocking_refusal_at_spawn_names_no_stored_file` |
| D-20 | `PreflightCanaryTests.A_blocking_result_names_every_blocking_file_and_no_stray_one` and each blocking test above (now naming its first file); `UnexpectedFileTests.A_blocking_check_that_named_files_shows_them_with_nothing_to_allow` (survives a restart); UI: `ProviderRuntimeRowTests.A_blocked_check_that_named_files_names_the_first` |
| D-11, D-21 | `UnexpectedFileTests.A_pass_clears_the_allowance`, `A_stored_allowance_for_another_set_trusts_nothing_after_a_restart` |
| D-22 | `PreflightCanaryTests.Without_an_identity_reader_the_tree_is_not_walked`, `Without_an_identity_reader_the_preflight_fails_and_runs_no_canary` |
| AC-8 | `UnexpectedFileTests.Hidden_characters_in_the_path_are_drawn_visibly`, `A_long_path_is_cut_in_its_middle`; Core: `ShownPathsTests`; UI: `ProviderRuntimeRowTests.An_unexpected_file_shows_the_path_as_the_engine_sent_it` |
