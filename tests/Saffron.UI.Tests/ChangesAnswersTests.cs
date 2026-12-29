using Saffron.Contracts.Changes;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The designer's answers of 2026-12-07 for the Changes panel (DELTA-2026-12-07-design-answers.md, frame ChangesPanel):
/// the sentences, the R mark and a rename's path, the later hunk's divider, the hidden characters' tags, the width the
/// diff scrolls sideways through, and the scope group's states.
/// </summary>
public sealed class ChangesAnswersTests : IDisposable
{
    private static readonly ThreadId Thread = Fixtures.MainThread;
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 16, 30, 0, TimeSpan.Zero);
    private static readonly ChangesNotes NoNotes = new(RecordedFrom: null, OutsideChanges: false, Gap: false, 0, 0, 0);

    private readonly List<Harness> _harnesses = [];

    public void Dispose()
    {
        foreach (Harness harness in _harnesses)
        {
            harness.Dispose();
        }
    }

    private async Task<(Harness Harness, ChangesViewModel Panel)> OpenedAsync(string fixture)
    {
        Harness harness = new(Fixtures.Create(fixture)!);
        _harnesses.Add(harness);
        ChangesViewModel panel = new(harness.World.Changes, harness.Ui, harness.Time, Thread);
        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);
        return (harness, panel);
    }

    private static ChangesSnapshot Listing(ChangesNotes? notes = null, bool working = false, int round = 1, bool shared = false) =>
        new(ChangesScope.ThisRound, ChangesEmpty.None, [new ChangedFile("a:b:0", ChangeKind.Modified, "a.txt")], 0, notes ?? NoNotes, RecordingState.Idle, working, shared, round);

    private static KeyChord Key(string name) => new(KeyModifiers.None, name);

    [Theory]
    [InlineData(ChangesEmpty.Scratchpad, ChangesScope.ThisRound, RecordingState.Idle, "The Scratchpad has no repository, so changes aren't recorded here.")]
    [InlineData(ChangesEmpty.NotARepository, ChangesScope.ThisRound, RecordingState.Idle, "This folder isn't a git repository, so changes aren't recorded.")]
    [InlineData(ChangesEmpty.GitUnavailable, ChangesScope.ThisRound, RecordingState.Idle, "Saffron can't run git, so changes aren't recorded.")]
    [InlineData(ChangesEmpty.NothingRecorded, ChangesScope.ThisRound, RecordingState.Recording, "Recording the starting point…")]
    [InlineData(ChangesEmpty.NothingRecorded, ChangesScope.ThisRound, RecordingState.Idle, "Nothing recorded yet. Changes are recorded at the end of each turn.")]
    [InlineData(ChangesEmpty.NoRoundYet, ChangesScope.ThisRound, RecordingState.Idle, "Changes show when this turn ends.")]
    [InlineData(ChangesEmpty.NoChanges, ChangesScope.ThisRound, RecordingState.Idle, "No changes in this round.")]
    [InlineData(ChangesEmpty.NoChanges, ChangesScope.WholeThread, RecordingState.Idle, "No changes yet.")]
    [InlineData(ChangesEmpty.Unreadable, ChangesScope.ThisRound, RecordingState.Idle, "These changes can no longer be read.")]
    [InlineData(ChangesEmpty.TooLargeToList, ChangesScope.ThisRound, RecordingState.Idle, "Too many files changed to list.")]
    public void Each_empty_panel_says_the_designers_sentence(ChangesEmpty why, ChangesScope scope, RecordingState recording, string sentence) =>
        ChangesSentences.ForEmpty(why, scope, recording, mostListed: 0).ShouldBe(sentence);

    [Fact]
    public void Too_many_files_names_the_engines_bound_with_thousands_separators() =>
        ChangesSentences.ForEmpty(ChangesEmpty.TooLargeToList, ChangesScope.ThisRound, RecordingState.Idle, mostListed: 20_000).ShouldBe("More than 20,000 files changed, too many to list.");

    [Fact]
    public async Task Git_missing_offers_open_providers_and_nothing_else_does()
    {
        (Harness gitHarness, ChangesViewModel git) = await OpenedAsync(Fixtures.ChangesGitMissing);
        (Harness scratchpadHarness, ChangesViewModel scratchpad) = await OpenedAsync(Fixtures.ChangesNoChanges);

        gitHarness.Ui.Run(() => (git.EmptyText, git.ShowsOpenProviders)).ShouldBe(("Saffron can't run git, so changes aren't recorded.", true));
        scratchpadHarness.Ui.Run(() => scratchpad.ShowsOpenProviders).ShouldBeFalse();
    }

    [Fact]
    public async Task Open_providers_asks_for_the_providers_page()
    {
        (Harness panelHarness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesGitMissing);
        int asked = 0;
        panelHarness.Ui.Post(() => panel.ProvidersRequested += () => asked++);

        panelHarness.Ui.Post(() => panel.OpenProvidersCommand.Execute(null));

        asked.ShouldBe(1);
    }

    [Fact]
    public async Task The_spinner_turns_while_the_starting_point_is_recorded_and_not_for_a_settled_sentence()
    {
        (Harness recordingHarness, ChangesViewModel recording) = await OpenedAsync(Fixtures.ChangesNothingYet);
        (Harness settledHarness, ChangesViewModel settled) = await OpenedAsync(Fixtures.ChangesNoChanges);

        recordingHarness.Ui.Run(() => (recording.EmptyText, recording.ShowsSpinner)).ShouldBe(("Recording the starting point…", true));
        settledHarness.Ui.Run(() => settled.ShowsSpinner).ShouldBeFalse();
    }

    [Fact]
    public void A_working_thread_says_which_round_shows_and_which_comes_next()
    {
        ChangesSentences.Notes(Listing(working: true, round: 1), Now, TimeZoneInfo.Utc).ShouldBe(["Working. Showing round 1; round 2 shows when it ends."]);
        ChangesSentences.Notes(Listing(working: true, round: 4), Now, TimeZoneInfo.Utc).ShouldBe(["Working. Showing round 4; round 5 shows when it ends."]);
        ChangesSentences.Notes(Listing(working: false, round: 4), Now, TimeZoneInfo.Utc).ShouldBeEmpty();
    }

    [Fact]
    public void The_notes_are_in_the_frames_order_and_my_checkouts_comes_last()
    {
        ChangesNotes notes = new(new DateTimeOffset(2026, 12, 5, 14, 2, 0, TimeSpan.Zero), OutsideChanges: true, Gap: true, SkippedLarge: 2, SkippedNested: 1, SkippedOther: 1);

        ChangesSentences.Notes(Listing(notes, working: true, shared: true), Now, TimeZoneInfo.Utc).ShouldBe(
        [
            "Working. Showing round 1; round 2 shows when it ends.",
            "Includes changes made outside this thread.",
            "Includes earlier turns whose changes couldn't be recorded on their own.",
            "2 files too large to record. 1 nested repository isn't recorded. 1 other file couldn't be recorded.",
            "Changes before 5 Dec at 14:02 weren't recorded.",
            "Everything that changed in this folder since the thread began.",
        ]);
    }

    [Theory]
    [InlineData(1, 0, 0, "1 file too large to record.")]
    [InlineData(0, 2, 0, "2 nested repositories aren't recorded.")]
    [InlineData(0, 1, 0, "1 nested repository isn't recorded.")]
    [InlineData(0, 0, 3, "3 other files couldn't be recorded.")]
    public void The_skip_counts_agree_with_their_numbers(int large, int nested, int other, string line) =>
        ChangesSentences.Notes(Listing(new ChangesNotes(null, false, false, large, nested, other)), Now, TimeZoneInfo.Utc).ShouldBe([line]);

    [Theory]
    [InlineData(2026, 12, 7, "Changes before 14:02 weren't recorded.")]
    [InlineData(2026, 12, 5, "Changes before 5 Dec at 14:02 weren't recorded.")]
    [InlineData(2025, 12, 5, "Changes before 5 Dec 2025 at 14:02 weren't recorded.")]
    public void A_late_start_names_the_time_and_the_day_when_it_was_not_today(int year, int month, int day, string line)
    {
        ChangesNotes notes = NoNotes with { RecordedFrom = new DateTimeOffset(year, month, day, 14, 2, 0, TimeSpan.Zero) };

        ChangesSentences.Notes(Listing(notes), Now, TimeZoneInfo.Utc).ShouldBe([line]);
    }

    [Fact]
    public void A_failed_recording_is_the_danger_line_above_the_list()
    {
        ChangesSnapshot failed = Listing() with { Recording = RecordingState.Failed };

        ChangesSentences.Status(failed).ShouldBe(("Changes from the last turn couldn't be recorded.", true));
    }

    [Theory]
    [InlineData("src/providers/registry.ts", "src/providers/provider-registry.ts", "src/providers/{registry.ts → provider-registry.ts}")]
    [InlineData("old/name.ts", "new/name.ts", "{old → new}/name.ts")]
    [InlineData("a/b/c/x.ts", "a/d/c/x.ts", "a/{b → d}/c/x.ts")]
    [InlineData("x.ts", "y.ts", "x.ts → y.ts")]
    [InlineData("src/x.ts", "lib/y.ts", "src/x.ts → lib/y.ts")]
    [InlineData("src/x.ts", "src/deeper/x.ts", "src/{ → deeper}/x.ts")]
    public void A_rename_is_drawn_with_what_its_two_paths_share_outside_the_braces(string before, string after, string drawn) =>
        ChangesSentences.RenamedPath(before, after).ShouldBe(drawn);

    [Fact]
    public void A_renamed_row_is_marked_r_and_named_with_both_paths()
    {
        ChangedFileRow row = new(new ChangedFile("a:b:0", ChangeKind.Renamed, "src/providers/provider-registry.ts", "src/providers/registry.ts"), _ => { });

        (row.Mark, row.Text, row.Path).ShouldBe(("R", "src/providers/{registry.ts → provider-registry.ts}", "src/providers/provider-registry.ts"));
        row.AccessibleName.ShouldBe("Renamed, src/providers/registry.ts to src/providers/provider-registry.ts");
    }

    [Fact]
    public void A_cut_list_ends_with_the_count_of_the_rest() =>
        new ChangedFileRow(312).Text.ShouldBe("and 312 more files");

    [Theory]
    [InlineData(FileDiffKind.TooLarge, null, 3355443L, null, null, "Too large to show: 3.2 MB.")]
    [InlineData(FileDiffKind.ModeOnly, 210L, 210L, "100644", "100755", "Only its mode changed: 644 → 755.")]
    [InlineData(FileDiffKind.NestedRepository, null, null, null, "160000", "A nested repository. Saffron doesn't record inside it.")]
    [InlineData(FileDiffKind.Empty, null, 0L, null, "100644", "Empty file.")]
    [InlineData(FileDiffKind.Binary, 44L * 1024, 48L * 1024, "100644", "100644", "Binary file. 48 KB, was 44 KB.")]
    public void A_file_that_is_not_drawn_has_the_designers_sentence(FileDiffKind kind, long? oldBytes, long? newBytes, string? oldMode, string? newMode, string sentence)
    {
        FileDiffHeader header = new("id", "f", ChangeKind.Modified, kind, oldBytes, newBytes, IsLink: false, oldMode, newMode);

        ChangesSentences.ForFile(header).Select(row => row.Text).ShouldBe([sentence]);
    }

    [Fact]
    public void A_link_says_where_it_now_points_with_the_target_in_mono()
    {
        FileDiffHeader header = new("id", "config/current", ChangeKind.Modified, FileDiffKind.Link, 8, 21, IsLink: true, "120000", "120000", "../shared/config.json");

        DiffLineRow row = ChangesSentences.ForFile(header).ShouldHaveSingleItem();

        row.Text.ShouldBe("A link, now to ../shared/config.json.");
        row.Runs.ShouldNotBeNull().ShouldBe([new DiffRun("A link, now to ", DiffRunKind.Text), new DiffRun("../shared/config.json", DiffRunKind.Code), new DiffRun(".", DiffRunKind.Text)]);
    }

    [Fact]
    public void A_text_file_that_is_a_link_on_one_side_only_has_no_sentence()
    {
        FileDiffHeader header = new("id", "docs/latest", ChangeKind.Deleted, FileDiffKind.Text, 8, null, IsLink: true, "120000", null);

        ChangesSentences.ForFile(header).ShouldBeEmpty();
    }

    [Fact]
    public void A_later_hunk_is_a_divider_naming_its_first_new_line()
    {
        DiffLineRow row = DiffLineRow.From(new DiffLine(DiffLineKind.Hunk, "@@ -210,6 +214,7 @@ start", OldNumber: 210, NewNumber: 214));

        (row.Kind, row.Text, row.AccessibleName).ShouldBe((DiffRowKind.Hunk, "Line 214", "Line 214"));
    }

    [Fact]
    public async Task The_first_hunk_gives_way_to_the_files_header_and_each_later_one_is_a_divider()
    {
        (Harness panelHarness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesPanelFrame);

        panelHarness.Ui.Run(() => panel.Lines.Rows.Where(row => row.Kind != DiffRowKind.Space).Select(row => (row.Kind, row.Text)).Take(6).ToList()).ShouldBe(
        [
            (DiffRowKind.FileHeader, "src/core/session.ts"), (DiffRowKind.Context, "  import { Session } from './types'"),
            (DiffRowKind.Removed, "- import { MODELS } from './anthropic-models'"), (DiffRowKind.Added, "+ import type { Provider } from '../providers/provider'"),
            (DiffRowKind.Hunk, "Line 214"), (DiffRowKind.Context, "  export async function start("),
        ]);
    }

    [Fact]
    public void A_hidden_character_is_drawn_as_its_code_point_in_a_tag_between_the_runs_of_text()
    {
        DiffLine line = new(DiffLineKind.Added, "const access = \"user� // check admin�\"", NewNumber: 9, Hidden: [new HiddenCharacter(20, 0x202E), new HiddenCharacter(36, 0x2066)]);

        DiffLineRow row = DiffLineRow.From(line);

        row.Runs.ShouldNotBeNull().ShouldBe(
        [
            new DiffRun("+ const access = \"user", DiffRunKind.Text), new DiffRun("U+202E", DiffRunKind.Tag), new DiffRun(" // check admin", DiffRunKind.Text),
            new DiffRun("U+2066", DiffRunKind.Tag), new DiffRun("\"", DiffRunKind.Text),
        ]);
        row.AccessibleName.ShouldBe("Added: const access = \"user U+202E // check admin U+2066\"");
        DiffLineRow.From(new DiffLine(DiffLineKind.Added, "a � b", NewNumber: 1)).Runs.ShouldBeNull();
        DiffLineRow.From(new DiffLine(DiffLineKind.Added, "\uFFFD", NewNumber: 1, Hidden: [new HiddenCharacter(0, 0xE0041)])).Runs!.ShouldContain(new DiffRun("U+E0041", DiffRunKind.Tag));
    }

    [Fact]
    public void A_lines_width_is_its_columns_in_mono_and_its_padding_with_each_tag_wider_than_a_column()
    {
        DiffLineRow plain = DiffLineRow.From(new DiffLine(DiffLineKind.Context, new string('x', 100), 1, 1));
        DiffLineRow tagged = DiffLineRow.From(new DiffLine(DiffLineKind.Added, "a�", NewNumber: 1, Hidden: [new HiddenCharacter(1, 0x202E)]));

        plain.Width.ShouldBe(Metrics.DiffPanel.DiffWidthOf(102, tags: 0), 1e-9);
        tagged.Width.ShouldBe(Metrics.DiffPanel.DiffWidthOf(4, tags: 1), 1e-9);
        Metrics.DiffPanel.DiffWidthOf(102, tags: 0).ShouldBe(16 + (102 * 7.2) + 16, 1e-9);

        // The whole window's letters are 12.5 px and its sides 20.
        Metrics.DiffPanel.WholeWidthOf(plain.Width).ShouldBe(20 + (102 * 7.5) + 20, 1e-9);
    }

    [Fact]
    public async Task The_diff_is_as_wide_as_its_widest_line()
    {
        (Harness panelHarness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesPanelFrame);

        panelHarness.Ui.Run(() => panel.DiffWidth).ShouldBe(panel.Lines.Rows.Max(row => row.Width), 1e-9);
        panelHarness.Ui.Run(() => panel.DiffWidth).ShouldBeGreaterThan(Metrics.DiffPanel.Width);
    }

    [Theory]
    [InlineData(KeyboardStop.Left, -1)]
    [InlineData(KeyboardStop.Right, 1)]
    public void Left_and_right_in_the_diff_move_it_sideways(string key, int direction) =>
        ChangesKeys.SidewaysFor(Key(key)).ShouldBe(direction);

    [Fact]
    public void Other_keys_and_chords_in_the_diff_do_not_move_it_sideways()
    {
        ChangesKeys.SidewaysFor(Key(KeyboardStop.Up)).ShouldBeNull();
        ChangesKeys.SidewaysFor(new KeyChord(KeyModifiers.Shift, KeyboardStop.Left)).ShouldBeNull();
    }

    [Fact]
    public async Task A_disabled_scope_group_takes_no_arrow()
    {
        (Harness panelHarness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesGitMissing);

        panelHarness.Ui.Run(() => ChangesKeys.ForScope(panel, Key(KeyboardStop.Right))).ShouldBeFalse();
        panelHarness.Ui.Run(() => panel.IsThisRound).ShouldBeTrue();
    }

    [Theory]
    [InlineData(Fixtures.ChangesScratchpad, false)]
    [InlineData(Fixtures.ChangesGitMissing, false)]
    [InlineData(Fixtures.ChangesNothingYet, false)]
    [InlineData(Fixtures.ChangesNoChanges, true)]
    [InlineData(Fixtures.ThreadWithChanges, true)]
    public async Task The_scope_group_is_disabled_while_there_is_nothing_to_list(string fixture, bool enabled)
    {
        Harness harness = new(Fixtures.Create(fixture)!);
        _harnesses.Add(harness);
        ChangesViewModel panel = new(harness.World.Changes, harness.Ui, harness.Time, fixture == Fixtures.ChangesScratchpad ? Fixtures.OutlineThread : Thread);
        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded);

        harness.Ui.Run(() => panel.CanChooseScope).ShouldBe(enabled);
    }
}
