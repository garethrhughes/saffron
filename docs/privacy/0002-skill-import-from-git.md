# 0002 — Privacy impact assessment: Skill import from a Git address, and export

**Feature:** [0012](../features/0012-slice-3e-skills-manager.md) (slice 3e step 2) · **Proposal:** none ([ADR 0050](../decisions/0050-the-skills-manager-comes-forward.md))
**Date:** 2026-12-07
**Author:** Developer Agent
**Screening answers that triggered it:** 1, 2, 3, 4

## What changes

Saffron fetches from the network on the user's behalf for the first time outside a provider: a shallow clone of a public
`https://` Git address the user types, so the host sees the user's IP address and which repository they fetched. The import
record keeps that address and the commit; Export writes a skill's files to a `.zip` the user places.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The Git address and the folder inside it, typed by the user | internal (can name a person's account on a host, e.g. `github.com/<user>/…`) | the From a Git address boxes (`src/Saffron.UI/Agents/AgentsViewModel.cs`); checked by `src/Saffron.Core/Definitions/Import/GitAddress.cs` | to fetch the skill | the user; the Git host (the address and path, in the request) | `saffron.db`, `definition_import.source` and `source_folder` (`src/Saffron.Storage.Sqlite/Migrations/0008_import_source.sql`) | as feature 0009's import origins: forgotten at the next import into that root that finds the skill gone, or with the data folder | never logged (`SkillSourceImportTests.Nothing_of_the_address_reaches_a_log`); a user or password in the address is refused before git runs |
| The commit fetched | internal | `git rev-parse` in `src/Saffron.Git/GitTool.Clone.cs` | to show what was imported, and the record | the user | `definition_import.source_commit` | as above | never logged |
| The user's IP address, the time, the repository requested, git's user agent and protocol traffic | pii (IP) | the network request git makes (`GitCommands.Clone`) | unavoidable to fetch | the Git host and anything between (TLS protects the content) | the host's own logs, not Saffron's | the host's retention (`unverified`, outside Saffron) | `https` only, no credential, no cookie, no proxy config read, no redirect followed: git's home and config home are an empty folder of Saffron's own (`GitEnvironment.Build`, `isolatedHome`; `GitCloneTests.A_clones_home_and_config_home_are_saffrons_empty_folder_not_the_users`), so neither `~/.gitconfig` nor curl's `~/.netrc` is read; a git older than 2.32 never clones (`GitCloneTests.A_git_older_than_2_32_never_clones_even_when_chosen_anyway`) |
| The cloned or extracted files | as the skill's content (the user's choice) | the host, or the package the user picked | to plan the import | the user | `<data>/imports/<id>/` | removed when the preview is imported, dropped, replaced or expired, and at start (`ThreadEngine.SkillSources.cs`, `DropScratch` and `DropEveryScratch`; the clone's empty git home is removed by `GitTool.CloneCheckedAsync` whatever comes of the clone; `SkillSourceImportTests.A_dropped_preview_takes_its_folder_with_it`, `…A_folder_left_by_a_stopped_app_is_removed_at_start`, `…A_repository_that_wants_a_credential_says_https_only_and_leaves_nothing`, `…A_package_with_a_path_that_leaves_it_is_refused_and_leaves_nothing`, `…A_clone_cancelled_while_it_fetches_leaves_nothing`) | hidden from every command (`CommandPolicy`: the data folder) |
| An exported `.zip` | as the skill's content | `ExportSkillAsync` | the user asked for a copy | whoever the user gives it to | where the user saves it | the user's | written only where the save dialog says, never through a link or into a linked folder, never over a file the added `.zip` names; the skill is read while no command runs in the project and each file is opened only inside the skill's real folder, so nothing outside it reaches the zip (`SkillManagerTests.Export_refuses_a_file_reached_through_a_folder_swapped_for_a_link_after_the_check`) |

## Necessity and proportionality

- **Why this data:** the address is the thing the user asked to fetch; the commit says which version came in and lets Import
  again show what changed. The IP address cannot be withheld from a host one connects to.
- **What less would do:** no credential of any kind is sent (the plainest safe choice; section 3 of the feature): a private
  repository can be cloned by the user and imported from the folder. No proxy, cookie or header is read from the user's git
  config, so nothing of theirs rides along.
- **Alternatives considered and rejected:** using the user's git credentials (an address typed or pasted in a dialog would
  get their tokens for that host; a redirect or `insteadOf` rule could send them elsewhere); SSH (runs the user's ssh with its
  config and agent); downloading a zip from the host's web API (vendor-specific, and the same disclosure).

## Transparency

- In the UI: the From a Git address item reads "A repository, or a folder inside one"; a private address fails with "Saffron
  imports from public https addresses only. Clone it yourself and import the folder." The page's "Where this one came from"
  shows the address and commit kept.
- Help or documentation: feature 0012, section 3.
- Terms or privacy policy: none kept in the repository.
- Changelog: "Import a skill from a .zip or .skill file, or a public Git address…" (the 3e step 2 entry).

## User rights

- **See it:** "Where this one came from" on the skill's page shows the address, the folder and the commit.
- **Export it:** Export writes the skill; the record itself is in `saffron.db`, readable by the user.
- **Correct it:** Import again rewrites the record from the same source; importing from another source replaces it.
- **Delete it:** removing the skill's folder and importing anything into that root forgets the row (`ForgetImportOrigin`,
  `WriteImportAsync` in `src/Saffron.Core/Threads/ThreadEngine.Import.cs`); removing the data folder deletes all. The host's
  own logs are outside Saffron.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Exposure to the operator (what they can now see) | Low | Low | Saffron has no operator; the Git host sees the fetch, as it would from the user's own git |
| Re-identification or linking across records | Low | Low | No identifier of Saffron's or the user's is sent: no credential, cookie or header |
| Inference from metadata (what ids, sizes, timing or relationships reveal) | Low | Low | The host learns that this IP fetched this repository at this time; the same as the user's own `git clone` |
| A leak of this data | Low | Low | The address and commit are in the local database, as the folder paths of feature 0009 already are; never logged |

Profiling and insider access do not apply: Saffron derives nothing and has no server.

## Confidentiality checks

- No user content reaches the host: the request carries the address and git's protocol only, never a file of the user's.
- The address and commit are never logged (fixed codes and counts only).
- Nothing new is decrypted or readable outside where it already was.

## Processors and transfers

The Git host the user names (GitHub, GitLab, any `https` host) receives the request. It is the user's choice of third party,
in the host's own region; Saffron adds no processor of its own.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** R-060 (the host sees the fetch; a hostile host can use the 60 s, 64 MiB and 10,000 files and folders a clone is allowed); R-061 (the clone runs outside the command sandbox; for the owner).
- **Decision:** proceed with conditions
- **Conditions:** public `https` only, no credential, git's home an empty folder of Saffron's own and git 2.32 or newer (infosec 3e step 2, M-1), never logged, the clone removed after the preview, at once when its dialog does not import (Cancel, Close or Pick another; review 0001, 3e step 2 m-1).
- **Decided by:** on Gareth Hughes's behalf, pending their review (Developer Agent, 2026-12-07, under ADR 0042 and ADR 0050,
  whose acceptance named this screening).

## Review

**Review by:** the next release, or 2027-12-07, whichever is sooner; or earlier when the data in the table changes.
