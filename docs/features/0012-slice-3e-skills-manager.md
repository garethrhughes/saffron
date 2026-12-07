# 0012 — Slice 3e step 2: the skills manager

**Date:** 2026-12-07
**Status:** Built (2026-12-07); infosec review BLOCK (M-1, M-2, L-1 to L-6), fixed 2026-12-07; the re-check found Export and Duplicate didn't look for a link again once they held the project (its M-1), fixed with the folder refused when a link and resolved before the walk (L-1) and the editor's read opened inside its folder (L-2); confirmed PASS WITH COMMENTS, its C-1 (a parent swapped for a link between the check and the resolve, on loads without the lease) fixed by checking the resolved place against where the folder lies under its root; R-061 is for
the owner.
**Source:** [ADR 0050](../decisions/0050-the-skills-manager-comes-forward.md) step 2 (accepted by Gareth Hughes, 2026-12-07:
"might as well do it now then", "Accept") and the frame `docs/design/Skills.dc.html`. Decisions below are accepted on record
under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): each follows the frame, 3a's limits, ADR 0028's rules for git,
or is a placeholder for a design question (DQ-116 to DQ-121). One part needs the owner: making a skill's own files runnable
by a command (section 8), which is not built.
**Related proposal:** [0001](../proposals/0001-architecture-plan.md), section 16 (slice 3)
**Related decisions:** [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md),
[0028](../decisions/0028-saffron-runs-git-against-untrusted-repositories.md),
[0038](../decisions/0038-saffron-runs-commands-in-its-own-sandbox.md), [0050](../decisions/0050-the-skills-manager-comes-forward.md)
**Builds on:** [0007](0007-slice-3a-agent-and-skill-files.md) (limits), [0009](0009-slice-3c-import.md) (preview, import record,
replace-only-if-unchanged), [0010](0010-slice-3d-agents-screen.md) (the save path), [0011](0011-slice-3e-skill-files.md) (a
skill's files, import of a skill folder, the project lease)

## Summary

The rest of the Skills frame. A skill imports from a `.zip` or `.skill` file and from a public Git address (a repository or a
folder inside one), through the same preview dialog and import record as a folder. A skill exports to a `.zip`, duplicates
as `<name>-copy`, and is added to an agent from its page. Its page says where it came from and can import it again to update
it. Safety's "Ask before running its scripts" is stored in the skill's own `SKILL.md` and read by the permission engine.

## Scope

**In scope**
- Import from a file: a `.zip` or `.skill` package, extracted safely into Saffron's own data folder, then planned as a folder.
- Import from a Git address: `https://` only, a shallow clone by Saffron's own git into Saffron's data folder, optionally a
  folder inside the repository, then planned as a folder.
- Export to a `.zip` the user picks a place for (the platform's save dialog).
- Duplicate: a copy named `<name>-copy`, then `-copy-2`…, its `name:` line rewritten.
- "Agents that carry it" with the frame's Add chip: adds the skill to an agent's `skills:` list through the agent save path.
- "Where this one came from" from the import record (a folder, a file, or a Git address and commit), with Import again to update.
- Safety: "Ask before running its scripts", stored in the skill's `SKILL.md`, shown with the frame's switch, and read by the
  permission engine for a thread whose agent carries the skill.
- The import record gains the kind of source, the commit and the folder inside a repository (migration 0008).
- Checked against `Skills.geometry.json` for what is drawn (section 10).

**Out of scope**
- The frame's description field ("When agents should reach for it"): its text is the `description:` line in the editor; a
  separate field is the Form view, slice 8.
- Private repositories, SSH, credentials of any kind, `http://`, a branch or tag other than the default (section 3).
- Making a skill's files runnable by a command (section 8): the owner's.
- Export of an agent, export of several skills at once, import of several skills from one package.
- Removing an agent's skill from the skill's page (the chip is not a button in the frame).

## Acceptance Criteria

1. A `.zip` or `.skill` holding one skill (its `SKILL.md` at the top or in one top folder) previews as that skill and imports
   into the place's `skills/` with its subfolders; the record names the file.
   — `SkillSourceImportTests.A_package_previews_from_its_file_and_imports_its_one_top_folder`
2. A package is refused, with the reason, when an entry is a link, a device or a pipe, encrypted, rooted, has a `..`, an empty
   or `.` part, a backslash, a drive, a hidden character or a reserved character, is more than 8 folders deep, or appears twice;
   when it has more than 200 files or 1,000 entries, a file over 4 MiB, more than 4 MiB in all, an entry that inflates more
   than 100 times, or an entry longer than it says; when the archive is over 16 MiB, not a zip, or a link. `.git`, Saffron's
   reserved names and `__MACOSX` are left out.
   — `SkillPackageTests` (one test per rule), `SkillSourceImportTests.A_package_with_a_path_that_leaves_it…`, `…git_folder_is_left_out…`
3. A Git address is accepted only as `https://host/path` with no user, password, query or fragment, no space or control
   character, at most 2,048 characters; `ssh`, `git@`, `file://`, `ext::`, `http://`, a local path and anything else are
   refused before git runs.
   — `GitAddressTests`, `SkillSourceImportTests.An_address_that_is_not_public_https_is_refused_before_any_clone`
4. The clone is shallow (depth 1, one branch, no tags, no submodules, no checkout of links, no template, no hooks), with only
   `https` allowed, no credential helper, no global or system config, `HOME` and `XDG_CONFIG_HOME` an empty folder of
   Saffron's own, no terminal prompt, a 60 s timeout, a 64 MiB cap and a 10,000-entry cap on the folder; a git older than 2.32
   never clones; its arguments appear only in `src/Saffron.Git`.
   — `GitArgumentsTests`, `GitCloneTests` (Saffron.Git.Tests: the argument list and environment, the version refusal, and real
   clones of a local repository through the test-only `AllowLocalClone` seam for the commit, a link checked out as a plain file
   and both caps)
5. A clone lands in Saffron's data folder, its `.git` is removed before it is read, an optional folder inside it is checked as a
   skill file path is, and it imports as a folder does; the record names the address, the folder and the commit.
   — `SkillSourceImportTests.A_Git_address_is_cloned…`, `…folder_inside_the_repository_that_leaves_it…`, `…no_SKILL_md…`,
     `…wants_a_credential…`, `Nothing_of_the_address_reaches_a_log`
6. Every temporary folder of a file or Git import is removed when its preview is imported, dropped, replaced or expired, and
   at start (`LoadAsync`). Dropped includes the dialog's Cancel, Close and Pick another, which let the preview go at once
   (`DiscardImportAsync`, review 0001, 3e step 2 m-1). — `SkillSourceImportTests.A_dropped_preview_takes_its_folder_with_it`,
   `…left_by_a_stopped_app_is_removed_at_start`, `A_package_preview_let_go_without_importing_takes_its_folder_with_it`,
   `A_clone_preview_let_go_without_importing_takes_its_folder_with_it`
7. Export writes a `.zip` with the skill's folder as its one top folder, every file of the skill and nothing left out of a skill
   (`.git`, reserved names, links); it never writes through a link, and `.zip` is added to a name without it.
   A skill holding a link is refused, as loading it would be; a project's skill is read while no command runs in the project,
   each file opened only inside the skill's real folder; a `.zip` added over an existing file, and a target whose folder is a
   link, are refused; no temporary file is left, cancelled or not. — `SkillManagerTests.Export_…` (seven tests),
   `SkillManagerTests.An_export_cancelled_while_it_writes_leaves_no_temporary_file`,
   `DefinitionSaveLeaseTests.A_project_skill_is_exported_only_after_the_command_running_in_the_project_ends`
8. Duplicate makes `<name>-copy` (then `-copy-2`…) with its `name:` line rewritten and every file; a name over 64 characters is
   refused. — `SkillManagerTests.Duplicate_…`
9. Add on "Agents that carry it" lists the place's ready agents that can carry it and don't (an agent that does not list `Read` cannot: review 0001, 3a m-1); choosing one adds the skill to its
   `skills:` list (flow, block or absent) through the agent save path, never over a change on disk.
   — `FrontMatterLinesTests`, `SkillManagerTests.The_Add_chip_offers…`, `…already_carries_it_is_refused`, `SkillsManagerDestinationTests`
10. The page shows where the skill came from (a folder, a file, a Git address with its folder and commit), or "Not imported:
    made here."; Import again previews from the same source and updates only a skill unchanged since it was imported.
    — `SkillSourceImportTests.Import_again_…`, `…made_here_has_no_origin…`, `SkillsManagerDestinationTests`
11. "Ask before running its scripts" is on unless the skill's `SKILL.md` says `scripts: run`; the switch writes that line
    through the `SKILL.md` save path; the sentence counts the skill's scripts.
    — `SkillScriptsTests`, `SkillManagerTests.A_skill_asks_before_its_scripts…`, `SkillsManagerDestinationTests.The_switch_…`
12. A command that names the folder of a carried skill that asks is asked about every time, with no Always allow, whatever the
    thread's rules. — `SkillScriptsPermissionTests`, `SkillManagerTests.A_command_that_names_a_carried_skill_that_asks…`
    (see section 8: a command cannot read the run's skill copies yet, so the check has nothing to guard in practice)
13. The drawn parts of the Skills frame are within 1 px in three themes. — `check-geometry.sh`, frame Skills

## 1. The engine

`IThreadService` gains these calls (`ThreadEngine.SkillManager.cs`, `ThreadEngine.Import.cs`):

| Call | What it does |
|---|---|
| `PreviewSkillPackageImportAsync(place, file)` | Extracts the package (section 2) and previews it as a folder |
| `PreviewSkillGitImportAsync(place, address, folder)` | Clones (section 3) and previews the folder as a skill |
| `PreviewImportAgainAsync(place, skill)` | Previews again from the source the import record names |
| `ExportSkillAsync(place, skill, file)` | Writes the `.zip` (section 5) |
| `DuplicateSkillAsync(place, skill)` | Section 6 |
| `AddSkillToAgentAsync(place, skill, agent)` | Section 7 |
| `SetSkillScriptsAskAsync(place, skill, ask)` | Section 8 |

`ImportAsync` is unchanged: every preview, whatever its source, imports through it. `SkillFolder` gains `Origin`
(`SkillOrigin`: kind, what is shown, the commit, whether Import again is offered), `AsksBeforeScripts`, `Scripts` (the paths
of its files of code) and `CanCarry` (the agents the Add chip offers). `ImportPreview.From` is the file's full path, with the home
folder as `~`, or the address without `https://` and its folder inside (review 0001, 3e step 2 n-2). `SkillDefinition` gains `AsksBeforeScripts`. `IGitTool` gains `CloneAsync`.

A preview of a file or Git import holds its temporary folder (`<data>/imports/<id>/`); the held preview names the source to
record. The engine removes that folder when the preview is imported, dropped (the dialog not importing, a new preview for the place, an expired one) or
at start. Nothing under `<data>` is visible to a command (`CommandPolicy`: the data folder is hidden).

## 2. Import from a file (`SkillPackage`)

A package is a zip (`System.IO.Compression`, in the base library: no new dependency). Before any byte is written:

- The file is a regular file and not a link, at most 16 MiB; not a zip is refused.
- At most 1,000 entries (folders included) and 200 files (3a's skill limit); each file at most 4 MiB and the files together at
  most 4 MiB (3a's); an entry over 1 KiB may not inflate more than 100 times its stored size (the zip-bomb guard); an entry
  that inflates past the size it declares is refused as it is read.
- A name is `/`-separated with no backslash, not rooted, no drive (`C:`), no empty, `.` or `..` part, no part over 255 bytes,
  ending in a dot or a space or holding a colon, no hidden character (`HiddenCharacters`), at most 8 folders deep: the rules of
  `SkillFolderFiles.Resolve`. A name that appears twice, compared without case, is refused.
- An entry whose Unix mode is a link, a device, a pipe or a socket is refused; an encrypted entry is refused.
- `.git` (any case), Saffron's reserved prefixes and `__MACOSX` are left out, in any folder, with the preview's "left out:
  its git folder" row for `.git`.
- The skill is the package's top, or its one top folder when the top holds nothing else (a `.skill` file is
  `<name>/SKILL.md`); a package with no `SKILL.md` there says so.

Each file is written new (`FileMode.CreateNew`) in a folder Saffron made a moment before in its own data folder; the folder is
then planned by `ClaudeImportPlanner` exactly as a picked folder (3a's limits, the import's conversion, the conflicts, the
record).

## 3. Import from a Git address

**Only public `https://`.** Saffron's first fetch on the user's behalf outside a provider uses no credential of any kind: no
credential helper, no global or system git config (so no `url.*.insteadOf`, no stored helper, no proxy setting, no
`http.extraHeader`), no terminal prompt, no `GIT_ASKPASS`, and an address with a user or password is refused. A private
repository fails with "Saffron imports from public https addresses only…". Why: using the user's git credentials would hand an
address typed in a dialog (or pasted from a page) the user's tokens for that host, and a redirect or `insteadOf` rule could take
them elsewhere; SSH would run the user's ssh with its own config and agent. A private skill can be cloned by the user and
imported from the folder.

`GitAddress.Check` (Core) accepts `https://host[:port]/path` and nothing else: absolute, scheme `https`, a host, no user
information, no query or fragment, no whitespace, control or hidden character, at most 2,048 characters, not starting with `-`.
The optional folder inside the repository passes `SkillFolderFiles.Resolve`.

`GitTool.CloneAsync` (`src/Saffron.Git`, `GitCommands.Clone`), into a new folder under `<data>/imports/`:

```
git -c protocol.allow=never -c protocol.https.allow=always -c core.symlinks=false -c http.followRedirects=false
    -c transfer.fsckObjects=true -c core.hooksPath=/dev/null -c core.fsmonitor=false -c credential.helper=
    -c submodule.recurse=false clone --depth 1 --single-branch --no-tags --no-recurse-submodules --template= --quiet -- <address> <folder>
```

with the environment built from nothing (`GitEnvironment`) plus `GIT_CONFIG_GLOBAL=/dev/null`, `GIT_CONFIG_NOSYSTEM=1`,
`GIT_TERMINAL_PROMPT=0`, `GIT_LFS_SKIP_SMUDGE=1` and `GIT_PROTOCOL_FROM_USER=0`, and `HOME` and `XDG_CONFIG_HOME` set to
an empty folder of Saffron's own beside the clone (`<data>/imports/<id>/git-home`, mode 0700, removed whatever comes of the
clone), so curl never reads the user's `~/.netrc` and no git reads `~/.gitconfig` (infosec 3e step 2, M-1). A git older than
2.32 ignores `GIT_CONFIG_GLOBAL` and would read `~/.gitconfig` (its `insteadOf`, `http.extraHeader`, `http.proxy`,
`http.cookieFile`), so the clone is refused on it (`git_too_old`: "Saffron needs git 2.32 or newer to fetch a repository.
Update git, or clone it yourself and import the folder."), even when the user chose to use that git anyway elsewhere. No LFS filter is configured anywhere, so no
smudge runs; `--template=` makes no hooks folder and `core.hooksPath` points nowhere; `core.symlinks=false` checks a link out
as a plain file. A 60 s timeout; the folder is looked at every 200 ms while git runs, and once more when it ends, and the
clone is stopped past 64 MiB or 10,000 files and folders (`too_many_entries`: "The repository has more than 10,000 files and
folders. Clone it yourself and import the skill's folder."); a look that fails keeps the last look's numbers. The clone runs
outside the command sandbox (R-061). Then
`git rev-parse --verify HEAD^{commit}` reads the commit (the repository's config is the one clone wrote), the `.git` folder is
removed, and the folder (or the folder inside it) is planned as a picked folder. Git's own words never leave `Saffron.Git`;
a failure is a fixed code (`clone_failed`, `needs_credentials`, `timed_out`, `too_large`, `too_many_entries`, `git_too_old`,
`git_unavailable`).

## 4. Where this one came from, and Import again

Migration `0008_import_source.sql` adds to `definition_import`: `source_kind` (`folder`, `file`, `git`; existing rows are
`folder`), `source_commit` and `source_folder`. The page shows the source as the user knows it: a folder or a file with the
home folder as `~`, an address with ` · <folder>` and ` @ <first 7 of the commit>`; a skill no import wrote reads "Not imported:
made here." with no button. Import again is offered for a skill the record names; it previews from the same source (the
folder, the file, or a new clone of the address and folder), planned as it was first imported, and the preview is cut to that
one skill: no agent and no other skill of the source comes with it, so the shared `engineering-rules`, whose recorded source is
the whole folder, comes again alone (review 0001, 3e step 2 M-1). A source that no longer holds the skill says so. The preview's
fingerprint stays the whole source's, so any change to the source between the preview and the import writes nothing. The import then decides as any import does: an unchanged skill is updated, a changed one kept (feature 0009,
section 6).

## 5. Export

The save dialog (`IFileChooser.PickSaveFileAsync`, in `Saffron.Contracts`, GTK's `FileDialog.save` on Linux) suggests `<name>.zip`; `.zip` is added when
the name has no extension. The skill's files are read as an agent is given them (`ReadSkillFilesAsync`: no link entered, `.git`
and reserved names left out, 3a's limits) and written as `<name>/<path>` entries to a temporary file beside the target, then
moved over it; the temporary file is removed whatever stops the write, cancellation included. A target that is a link, or
whose folder is ("Saffron doesn't write into a folder that's a link. Choose another folder."), is refused. When `.zip` is added
and a file of that name is there, the export is refused ("There's already a `<name>.zip` there. Choose it by its full name to
replace it, or choose another name."): the dialog confirmed the name typed, not this one. A skill holding a link is refused
("The skill has a symlink, `<path>`."), as loading it for an agent is. A project's skill is read under the project's lease, as
Duplicate reads it, and every file is opened only inside the skill's real folder (`ReadSkillFilesAsync` checks the open file
through `/proc/self/fd`), so a file or folder a command swaps for a link is refused, never read (infosec 3e step 2, M-2; the
same check now covers the agent file and the skills read when a thread starts). Nothing is written into the skill.

## 6. Duplicate

`<name>-copy`, then `<name>-copy-2`… (the first free name in the place's `skills/`), refused when the name would pass 64
characters. Every file is copied as read (as export), `SKILL.md`'s `name:` line is rewritten to the new name and the copy is
parsed before it is written; it is written as an import writes a skill (a temporary folder moved in whole), under the
project's lease. No import record: the copy was made here. The copy opens. Duplicate is an async command: while one is on
its way the button is off, so a double click makes one copy (review 0001, 3e step 2 m-4).

## 7. Agents that carry it

Add opens the place's agents that load, list `Read` (review 0001, 3a m-1), can carry it, and do not (a project's skill: the project's agents; every project's
skill: every project's agents, and a project's agent when the project has no skill of that name). "No skill of that name" means
no `skills/<name>` in the project's `.saffron/` at all, whether or not one of its agents carries it, and a link there counts as
one (review 0001, 3e step 2 M-2); adding refuses the same agents the chip leaves out. Choosing one rewrites only
its front matter's `skills:` (`FrontMatterLines.AddToList`: a flow list `[a, b]` gains the name, a block list gains a `- name`
line with the same indent, no key gains `skills: [name]` before the closing fence) and saves through `SaveDefinitionAsync`'s
agent path: the parser, the version read, the project's lease. Nothing listed reads "Every agent here carries it." (DQ-118).

## 8. Safety: Ask before running its scripts

**Stored** in the skill's own `SKILL.md`, Saffron's file: `scripts: ask` (the default when the line is absent) or `scripts: run`.
`SkillParser` reads it (any other value is a problem on its line). The switch writes the line through the `SKILL.md` save path
(`FrontMatterLines.Set`: replaced in place, or added before the closing fence) and reads the page again.

**The sentence** under it: "An imported skill can carry code. This one has none." / "…This one has one: `scripts/count.py`." /
"…This one has 3: `scripts/a.sh` and 2 more." (DQ-120). When the skill's files could not all be read, whether it has
code is not known, and the sentence says so: "…Saffron couldn't read all of this one's files, so it can't say whether
this one has any." (placeholder DQ-139, review 0001, 3e step 2 m-3; `SkillFolder.ScriptsUnknown`). A file is code when it starts with `#!`, is an ELF, Mach-O or PE
binary, or its extension is one of `sh bash zsh fish py js mjs cjs ts rb pl php lua ps1 bat cmd exe dll so dylib jar`.

**Honoured** in the permission engine: for a thread whose agent carries a skill that asks, a command whose text holds the
folder of that skill's copy (`<run>/skills/<name>`) is asked about every time, before the thread's Always-allow rules, with no
Always allow offered, and the card's rule line "This runs a file of a skill that asks before its scripts run." (rule code
`ask:skill_scripts`).

**What stops short (for the owner).** A thread's skill files are written to its run folder in Saffron's data folder, and the
command sandbox hides the data folder from every command (`CommandPolicy`, [0038](../decisions/0038-saffron-runs-commands-in-its-own-sandbox.md)).
So today no command can run a skill's file at all: the check above has nothing to catch, and an agent can only read the scripts
(Read is given the skills folder read-only). Letting commands run a skill's scripts means binding the run folder's `skills/`
into the sandbox, read-only: a change to what a command can see, a security decision for the owner (ADR 0042). Until then the
setting is stored, shown and checked, and every skill's scripts are in effect "never run". An agent that copies a script's
text into the working folder with Write and runs that copy is not caught by the folder check (R-059).

## 9. The page

As `Skills.dc.html` draws it: Duplicate and Export (raised, 6/12, 13 px at 500) at the header's right; under "Agents that carry
it" the chips and the dashed Add chip (opens a `Popover` of agents); the right column's Import a skill with From a folder, From
a file ("A .zip or .skill package") and From a Git address ("A repository, or a folder inside one"); then, under a border,
WHERE THIS ONE CAME FROM with the source in Geist Mono 12 and "Import again to update" (raised, 5/10, 12 px); then, under a
border, SAFETY with the switch (34 by 20, the thumb 16) and its sentence.

**From a Git address (placeholder, DQ-116)**: the frame draws the item only. It opens two boxes under it, the address
(placeholder `https://github.com/owner/repo`) and the folder inside it (placeholder `skills/caveman`, optional), with Import
and Cancel; Enter imports. The boxes close and the import's preview opens; a refusal is the import's dialog with its reason
("Import a skill"), as a refused file is.

**Export's result (DQ-117)**: the line under the editor would mislead (it is about the file); a short dialog "Exported"
naming the file, with Close. A refusal says why in the same dialog.

## 10. Fidelity

`tests/fidelity/Skills.slice3e.json` adds: Duplicate, Export, the Add chip, From a file, From a Git address, the origin's
heading and Import again, Safety's heading and the switch. The frame's description field is still not built, so the editor's
y and h, and the chips' y, are not compared. On GTK the FlexLayout counts an item's margin twice, so the chips' 6 px gap
is each item's padding instead.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The import record now stores a Git address (which can name a person's account on a host) and the commit; a clone sends the user's IP address to the host |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The Git host the user names learns their IP address and which repository they fetched, at what time |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Export writes a skill's files to a `.zip` the user places; clones and extracted packages are kept in the data folder until imported or dropped |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | A network call to a Git host the user types, carrying the address and git's protocol traffic |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** PIA: [docs/privacy/0002-skill-import-from-git.md](../privacy/0002-skill-import-from-git.md)

## Security

- Every write into a project's `.saffron/` holds the project's command lease (feature 0011, M-1) and is written where the
  folder really was: imports through `ImportWriter`, the agent's `skills:` and the Safety line through the save paths,
  Duplicate through `ImportWriter.WriteSkillAsync`.
- Nothing Saffron extracts or clones is ever run, and git runs on the clone only to read its commit, with the clone's own
  config (written by `git clone`, not the remote) and the fixed pairs. The clone's `.git` is removed before anything reads
  the folder.
- Logs name kinds, counts and fixed codes; never an address, a path, a file name or a commit.
- Residual: R-059 (a script copied by an agent), R-060 (a public host sees the fetch; a hostile host can serve 64 MiB and
  60 s of traffic).

## Risks

- **R-059** The scripts check is advisory: it matches the folder's text in the command, so `cd` and a relative path, quoting,
  a variable or glob, a planted link, or a script's text written into the working folder evade it. Today no command sees a
  skill's files (section 8); if the owner opens them to commands, the control must be at the mount level.
- **R-060** A Git import reaches the network: the host learns the user's IP and the repository; a hostile host can make a clone
  use its 60 s, 64 MiB and 10,000 entries. No credential is ever sent, and nothing of the user's home is read.
- **R-061** The clone runs outside the command sandbox, on content from the internet (for the owner).

## Open Questions

- **DQ-116** (designer) From a Git address is drawn as an item only: built as two boxes under it, address and folder, with
  Import and Cancel.
- **DQ-117** (designer) Export's result is not drawn: built as a short dialog naming the file.
- **DQ-118** (designer) The Add chip's list is not drawn: built as a `Popover` of agents; with none, "Every agent here carries it."
- **DQ-119** (designer) "Where this one came from" for a skill no import wrote is not drawn: built as "Not imported: made here."
  with no button.
- **DQ-120** (designer) Safety's sentence when the skill has code: built as "This one has one: `<path>`." or "This one has N:
  `<path>` and N-1 more."
- **DQ-121** (designer) The switch's off look (frame draws on only): built as surface-raised with the thumb at the left.
- **DQ-123** (designer) Import again's preview says only the skill's name, as any import's does: it does not say what changed
  since the last import ("N files changed", and any code file that is new). Saying so needs a new preview line and its words
  and place (infosec 3e step 2, info); not built.
- **For the owner** (security, ADR 0042): whether a thread's commands may run its skills' files (bind `<run>/skills/` read-only
  into the sandbox). Until then the setting has nothing to stop.
