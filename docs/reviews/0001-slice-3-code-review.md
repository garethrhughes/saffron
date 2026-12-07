# Slice 3 code review, 2026-12-07

Slice 3 went through infosec only. The owner paused slice 4 on 2026-12-07 until it had a code review ("Pause 4 entirely, 3 needs to be reviewed properly"). Seven `reviewer` agents each read one part as the code stands at 4a131e2. Each part's findings are fixed through the `developer` agent, test first, with infosec on the fixes. This file is the list they work from; mark each finding fixed with its commit.

| Part | Verdict | Majors |
|---|---|---|
| 3a agent and skill files | BLOCK | 1 |
| 3b declared output | PASS WITH COMMENTS | 0 |
| 3c import | BLOCK | 1 |
| 3d Agents and skills destination | BLOCK | 4 (one is evidence for AC-10) |
| 2026-12-07 design answers (ADR 0049) | BLOCK | 2 |
| 3e step 1, editor fixes, third round | PASS WITH COMMENTS | 0 |
| 3e step 2, skills manager | BLOCK | 2 |

Severity: M is Major (blocks), m is Minor, n is a nit. Line numbers are at 4a131e2.

## Slice 3a code review (6fbac39..715eebd) — BLOCK
M-1 Unparseable stored copy falls back to assistant with every tool, no instructions (ThreadEngine.Agents.cs:122-145, ThreadEngine.cs:98-101). Scenario: 3a agent with ~64KB returns: block, upgrade to 3b (MaxSchemaBytes) -> on restart AgentFrom null -> all tools. Fix: fail closed (Failed/needs_you, no tools) or store parsed tools/model/schema with copy; test for unreadable copy. **Fixed in cfb38e7** (fails at the turn, `agent_copy_unreadable`, no tools; sentence DQ-127).
m-1 Agent with skills but no Read told to read SKILL.md it cannot reach (Agents.cs:159-188; SpawnContract --add-dir only if tools). Fix: refuse at load, notice, or inline SKILL.md bodies. **Fixed in e65c3a2** (an agent with skills must list Read, or it does not load; Add offers only such agents) **and 066e591** (the importer leaves the shared skill out of an agent with no Read, so what it writes loads; DQ-129, DQ-141).
m-2 Chip sends name only; a project agent appearing after choosing the home one runs instead (NewThreadViewModel.cs:671; LoadAgentAsync first root). Fix: pass origin, load only that root. **Fixed in e65c3a2** (the chip starts the agent from the root it was chosen in) **and 7ea8f63** (Try in a thread too).
m-3 CheckName always reports line 2 (DefinitionParsers.cs:43-52). Fix: pass name node's line; same for SKILL.md. **Fixed in e65c3a2.**
m-4 Missing skill problem has no line (DefinitionStore.cs:266). **Fixed in e65c3a2.**
Nits: 0007 §2 D-7 perf test missing; §7 names SkillParserTests (absent), golden files (inline), AC-9 two-thread engine test (single thread only); §1.2 unknown model: load error not enforced (infosec L-1 open); ReadThreadCopyAsync LEFT JOIN + (byte[]) cast -> InvalidCastException on missing content row (**fixed in cfb38e7**). **Fixed in e65c3a2** (D-7 count test, AC-9 two-thread test; the unknown model is a load error, DQ-130, with 50f71bc for a model list that cannot be read, DQ-142) **and fd35abe** (§7 names the tests that exist; schemas inline).
AC gaps: AC-4 denial only tested with empty grant; AC-6 unreadable-copy untested. AC-4: **fixed in e65c3a2** (a tool left out is denied while the agent's tools run). AC-6: **does not reproduce**: cfb38e7's unreadable-copy tests cover it.

## Slice 3b (715eebd..80bbd21) — PASS WITH COMMENTS
m1 Lone surrogate escape "\ud800" -> GetString throws InvalidOperationException in ReturnsValidator (only JsonException caught, :47; GetString :117,138,155,212; ReturnedJson.Ordered WriteTo) -> turn fails ProviderError/adapter_exception, no ask-again. Fix: catch, fixed reason "{name} is not valid text."; test. **Fixed in 3f829a3** (DQ-131).
m2 After attempt 2, TurnEnded/LogTurnFailed logged under step 1's stepExecutionId (attemptScope disposed, ThreadEngine.cs:889,929); StartAfterTurnSnapshot(…, stepExecutionId) tags step 1 (:937) while catch-up (Snapshots.cs:61) tags step 2. Fix: scope around FinishAsync; pass step. **Fixed in 3f829a3**; the Changes round it then over-counted is fixed in f2c3555.
m3 Windows: 64 KiB schema cap exceeds CreateProcess 32,767 chars; error 206 not mapped -> RuntimeMissing (infosec M-1 symptom). Map 206, lower cap or doc gap (Windows CI off). **Fixed in 3f829a3**: 206 maps to `arguments_too_long`; the cap is unchanged; the gap is R-062 and docs/ci.md.
m4 Test gaps: ReadOlderAsync beforeSeq-1 paging across ReturnedItem; validator duplicate key, objects not array/>1000, nested not object, control/NUL/drive/backslash paths; no-session first miss; Stop/Pause/recovery during attempt 2. **Fixed in 3f829a3** (tests; none found a bug).
n5 Stop just after attempt 1 still writes asked-again step (ThreadEngine.cs:887): ThrowIfCancellationRequested first. **Fixed in 3f829a3.**
n6 Card says "asked twice" when no-session failed at attempt 1 (RunSentences.cs:155). **Fixed in 3f829a3** (DQ-132).
n7 AC-3 "names each problem by field" vs undeclared field unnamed (deliberate) — fix AC wording; 0008 status line says check-live scenario owed but drive_live.py:994 S3-B covers it. **Fixed in 5a60620.**

## Slice 3c code review (1fe582f, a660e5d, 3c half of bac1955) — BLOCK
M-1 Loose front-matter reader (used when strict YAML fails, e.g. unquoted ": " in description) glues block lists into one scalar: disallowedTools "- Bash - Write" matches nothing -> agent imported with full tool list it forbade (bypasses infosec 3c M-1); block-list tools: -> tools: []. LooseFrontMatterReader.cs:56-59,66-74 -> ClaudeFormat.cs:122-158,330-335. Reproduced. Fix: return YamlList for "- item" lines or refuse; fail closed on '-'-prefixed unknown tool; tests for both shapes. **Fixed in 1cbff10** (block lists read as lists; an unreadable disallowedTools entry refuses the agent).
m-1 Cancelled preview never released (ThreadEngine.Import.cs:65-81; WorkspaceViewModel.cs:411-414). Fix: DiscardImport on Cancel/Pick another, or sweep expired. **Fixed in b462dbf** (the dialog lets the preview go on any answer but Import).
m-2 Partial import reported as link/unwritable refusal, list not refreshed (Import.cs:247-253; ImportSentences.cs:284; WorkspaceViewModel.cs:419-423). Fix: ImportPartial result naming what was written; refresh. **Fixed in b462dbf** (`ImportPartial`; DQ-133).
m-3 Untested: ForgetImportOrigin (data-inventory.md:132 cites a test that doesn't cover it), preview time expiry and one-per-place, mid-write failure/SweepLeftovers, AC-8 hash/time columns; "source never written". **Fixed in b462dbf** (tests).
m-4 Brief 0009 stale: status line "Owed: infosec", §9 nonexistent test classes (ClaudeAgentConverterTests, ImportDialogTests), §7 two-button dialog. **Fixed in e72f962.**
Nits: n-1 NothingToImport doc comment (Detail is whole path); n-2 AC-4 "other relative links counted" vs code (only ../ ./; titled links neither); n-3 rules/ 8-deep becomes 9-deep in engineering-rules -> unloadable skill, KeepChanged forever; n-4 model list not in fingerprint; n-5 ImportWriter.WriteSkillAsync IO error after moving old aside -> old copy swept. **All fixed in b462dbf** (n-2: the code now counts every relative link, as AC-4 says); n-5's put-back that itself fails is kept aside in b934f27.

## Slice 3d (a660e5d..40236ae) — BLOCK
M1 Fixing a broken agent and saving still shows the problem; Try stays off (AgentsViewModel.cs:784,787,860,545,867): Document.Problem never cleared; _rowProblem kept for any row. Fix: clear Document problem on save; keep row problem only for hidden rows; test. **Fixed in b1fdf6a.**
M2 Unreadable listed agent (>256KiB, not UTF-8, link) opens to nothing: Close() hides status line (AgentsViewModel.cs:754-758; AgentsView.xaml:111). Fix: keep row selected, show row problem without a document; test. **Fixed in e3c1cf4.**
M3 Save result applied to whatever file is open when the save (waiting on the command lease) finishes (AgentsViewModel.cs:849-881): Discard doesn't discard; wrong _savedText/_version; rename case can write another file's text. Fix: load token check in continuation; block leaving or show Saving…; test. **Fixed in 3e9f307** (the save lands only on its own file; switching files waits for it).
M4 AC-10 minimum window size unverified (no fidelity file). Run check or mark partly unverified. **Fixed in 8cd2362**: run by hand at 960x640 in three themes; AC-10 marked partly unverified (no expected boxes at the minimum size).
m1 Discard from leave dialog leaves RefusedLine (AskThenAsync :978-982). **Fixed in dd82ab4.**
m2 New agent failure written into open file's status line, sticks (:940). **Fixed in dd82ab4** (a dialog; DQ-135, DQ-136); Duplicate's twin in 0b6708e (DQ-143, DQ-144).
m3 Refresh never re-reads clean open file -> stale text (:557). **Fixed in dd82ab4.**
m4 Reload discards unsaved edits without asking (:912-917) — design (DQ-88), decide on record. **Raised as DQ-128** to the designer (it touches DQ-88); not changed.
m5 After held move + Discard, New agent/Import act on old place (:929,946). **Fixed in dd82ab4** and, for the leave dialog's Discard and the skill imports, **407b2a3**.
m6 Accessibility: View switch selected state, row state not announced. **Fixed in dd82ab4** (DQ-137).
m7 0010 doc labels stale (New agent or skill, Import a skill), "that are not saved" wording, test counts. **Fixed in d62b97f.**
n1 _place() read off UI thread in RefreshAsync after ConfigureAwait(false). **Fixed in dd82ab4.**
n2 NewAgentAsync refusals not logged (AC-9). **Fixed in dd82ab4** (event 1101, the reason code only).

## 2026-12-07 design answers (40236ae..58b4de0) — BLOCK
M-1 { } JSON view escapes ' < & é (Utf8JsonWriter default encoder) (EventProjection.cs:35,193-212). Fix: UnsafeRelaxedJsonEscaping/UnicodeRanges.All + HiddenCharacters.Replace(keepLineBreaksAndTabs); test with ' < é U+202E. **Fixed in 3940a6b** (hidden characters now draw as U+FFFD).
M-2 CLI refused_script / refused_no_version shown as "Fix its permissions" (RunSentences.cs:252; ProviderSettingsService.cs:875,885; RuntimeResolver.cs:60,66). npm claude is a node script. Fix: carry reason like GitRefusalCodes; own sentences (designer wording if new). **Fixed in f2656b7** (RuntimeTrust.Script / NoVersion; sentences DQ-125, DQ-126).
m-1 DQ-82 round number counts after_turn rows, off by one per failed snapshot (ChangesService.cs:199). **Fixed in ef467ea and f2c3555** (the round counts turns, so neither a lost end nor an ask-again moves it).
m-2 File turned into folder: D row says "can no longer be read" (GitTool.Diff.cs:102; PatchParser.cs:97-100). Keep own section. **Fixed in ef467ea and 4384a28** (the first section must name the entry's path).
m-3 GitUnsure row tail still the agent-facing sentence (PermissionEngine.cs:70-74). **Fixed in ef467ea** (DQ-134).
m-4 Features 0005 (--no-renames lines 358,360,809,2551) and 0008 (placeholder lines 4,43,146) need "amended by ADR 0049" notes. **Fixed in d9de76d.**
n-1 GitTool.Diff.cs:32-38 renames/no-renames form may switch on re-list timeout. **Fixed in ef467ea.**
n-2 EventProjection.cs:24 comment calls cut JSON "the reply". **Fixed in ef467ea.**
Gaps: DQ-70 fade, DQ-79/83 focus rings, DQ-84 another-year, item 8 layout untested. DQ-70 fade: **fixed in ef467ea and 91a34d1** (test). DQ-84: **does not reproduce**: `ChangesAnswersTests` and `BranchAgeTests.Another_years_date_carries_the_year` test it already. DQ-79/83 focus rings and item 8's layout stay visual checks (ADR 0054).

## 3e step 1 + editor fixes + third round (58b4de0..58227df) — PASS WITH COMMENTS
m1 Files column lists names Resolve refuses (part ending '.'/space, ':'), CanOpen true; opening closes whole skill page (SkillFolderFiles.cs:118,126; ThreadEngine.SkillFiles.cs:110; AgentsViewModel.cs:754-758). Fix: Unreadable when Resolve null; widen Why; test. **Fixed in 238464f** (DQ-138).
m2 One unreadable subfolder (chmod 000) -> ReadSkillAsync null -> empty files + "No agent carries it yet" wrongly (SkillFolderFiles.cs:98; SkillFiles.cs:93; AgentsViewModel.cs:240,575-597). Fix: per-folder catch -> Unreadable row. **Fixed in 238464f.**
m3 Command lease for Add a file and New skill untested (SkillFiles.cs:42,275). Add DefinitionSaveLeaseTests cases. **Fixed in 238464f** (tests).
m4 Feature 0011 stale: AC6/§3/summary describe removed dialog, cites missing test; Risks says .git counted. **Fixed in 91c1262.**
m5 Editor wheel workaround drops small touchpad deltas (EditorWithoutScrollerIgnoresTheWheel.cs:87): keep fractional remainder; test. **Fixed in 238464f.**
n6 Tooltip not removed when an ancestor is hidden while showing (TooltipPresenter.cs:132-149,192-218); narrow comment or recheck; test. **Fixed in 238464f.**
n7 Add a file "SKILL.md/notes.md" reports link/unwritable; should say "SKILL.md is a file, not a folder". **Fixed in 238464f** (DQ-140).
Gaps: DQ-91 shadow/no-scrim untested; DQ-93 fidelity only. DQ-91 shadow: **fixed in 238464f** (test); its no-scrim and DQ-93 stay fidelity checks (ADR 0054).

## 3e step 2 + import dialog (58227df..d1fe454) — BLOCK
M-1 Import again offered for engineering-rules (shared skill, source = whole folder) but always refused by OnlySkill check; also refused when a skills/<folder>/ skill's name: differs from folder (SkillSources.cs:59-61; Import.cs:58-63; ClaudeImportPlanner.cs:245). Fix: re-plan as first imported and filter to the named skill (or record which skill), or don't offer for shared; tests for folder/file Import again. **Fixed in ecfc86c** for engineering-rules. The name-differs case did not reproduce: such a skill is refused at import (ClaudeFormat.cs CheckName), so it never has a record; a picked folder named otherwise works (tests pin both; reviewer confirmed).
M-2 Add chip offers project agents for a home skill even when project has its own skill of that name -> agent loads project's skill silently (SkillManager.cs:58-67). Fix: projectHasIt = Directory.Exists(SkillTarget(projectRoot, name)); test. **Fixed in caf125c.**
m-1 Cancelled preview keeps package/clone folder (up to 64 MiB) until another preview/restart; AC-6 and PIA 0002:83 overstate. Fix: DropPreviewAsync on non-import answers + expiry timer (same as 3c m-1). **Fixed in b462dbf** (one preview store with 3c), tests in d4f6333, docs in 140cead.
m-2 PIA 0002:21 cites nonexistent tests; real: A_dropped_preview_takes_its_folder_with_it, A_folder_left_by_a_stopped_app_is_removed_at_start, A_repository_that_wants_a_credential_says_https_only_and_leaves_nothing, A_package_with_a_path_that_leaves_it_is_refused_and_leaves_nothing. **Fixed in 9afa422.**
m-3 Safety says "This one has none" for a skill that couldn't be read (SkillManager.cs:40-43; AgentsViewModel.SkillsManager.cs:118-120). Fix: unknown state + sentence. **Fixed in 12064fc** (DQ-139).
m-4 Duplicate is sync RelayCommand firing async; double-click runs twice (AgentsViewModel.SkillsManager.cs:204-205). Fix: AsyncRelayCommand. **Fixed in 12064fc.**
m-5 Untested: encrypted zip entry refusal; single entry >4 MiB; user-cancelled clone. **Fixed in 12064fc** (tests).
n-1 GitAddress '..' check can't fire (Uri collapses dot segments) — check raw path or return AbsoluteUri. **Fixed in 12064fc.**
n-2 0012 §3 clone omits -c submodule.recurse=false; §1 From is full path with ~. **Fixed in 9afa422.**
n-3 SkillPackage const Directory hides System.IO.Directory. **Fixed in 12064fc.**


## The Majors' fixes (2026-12-07)

Every Major above is fixed through the `developer` agent, test first (cfb38e7 to 8cd2362), recorded in [ADR 0053](../decisions/0053-fixing-slice-3s-code-review-the-majors.md). The `reviewer` passed the fixes with comments (no Blocker or Major); `infosec` approved them with one Medium and three Lows.

Follow-up round, from those reviews (each test first; reviewer PASS WITH COMMENTS, infosec APPROVED on re-check):

- A nested `disallowedTools` entry (a list or map) refuses the agent instead of widening it (reviewer minor 1, infosec L-1): **fixed in 92a364b**, which also corrects feature 0009's sentence on mixed lines (reviewer minor 5).
- A thread with a workflow copy never loads as the assistant, and a missing workflow or agent content row reads as missing, not an exception (infosec M-1, reviewer minor 4): **fixed in bc35694**; feature 0013 says what 4a must keep.
- A skill file whose content row is gone marks the copy unreadable (infosec L-2, reviewer minor 4): **fixed in ae2771b**.
- Discard does nothing once a save has started under its dialog (reviewer minor 2): **fixed in f8f361a**.
- Tests for Check again giving Script or NoVersion, `GrantedFor` with an unreadable copy, and U+2028, U+2029 and U+0085 in the JSON view (reviewer minors 3 and 7, infosec L-3): **0b62b4d**.
- Semgrep could not parse `SqliteThreadStore.cs` after bc35694, so its SQL went unscanned (re-review minor): **fixed in 53b8c7a**; corrections log row 40.
- Reviewer minor 6 (mark each finding with its commit): done in 257a9bd and here.

## The Minors' and nits' fixes (2026-12-07)

Every Minor and nit above is marked: fixed with its commit, "does not reproduce" with why, or raised to the designer (3d m4, DQ-128). Four `developer` agents fixed the parts test first (3a and 3b; 3c and the design answers; 3d; 3e steps 1 and 2), recorded in [ADR 0054](../decisions/0054-fixing-slice-3s-code-review-the-minors-and-nits.md). New sentences are placeholders, DQ-129 to DQ-144 (design delta [2026-12-07 build plan](../design/DELTA-2026-12-07-build-plan.md), last section).

The `reviewer` first returned BLOCK, with two Majors the fixes had made: the importer could write an agent with skills and no Read, which the new rule then refused to load (infosec rated it Medium); and the Changes round counted an ask-again turn twice, from 3b m2 and design answers m-1 together. Those, its Minors (a model list that cannot be read, Duplicate's refusal, the skill imports' place) and infosec's Lows (the skill put-back, the patch's first section, hidden characters in a problem) are fixed, each test first, in 066e591, f2c3555, 50f71bc, 0b6708e, 407b2a3, b934f27, 4384a28, 165fbb8 and 7ea8f63. On re-check the `reviewer` passed with comments and `infosec` approved. What stays deferred, and why, is in ADR 0054.
