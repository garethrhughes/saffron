using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0018, AC-7 (WorkflowCards; DQ-193, DQ-194): a path a step returned is a link in the returned block, on the
/// sign-off card and in Stages' Result; opening it asks the engine for the file and shows it read-only in a dialog drawn
/// in the window, or says why not. Open report opens the report the same way. Nothing is handed to the OS.
/// </summary>
public sealed class FileViewTests : IDisposable
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);
    private static readonly KeyChord Tab = new(KeyModifiers.None, KeyNames.Tab);
    private static readonly ThreadId Id = new("t1");

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private FakeThreadFiles Files => _harness.World.Files;

    private async Task<DialogRequest> OpenedAsync(string path)
    {
        FileViewer viewer = new(_harness.Services, Id, _ => false, copy: null, CancellationToken.None);
        viewer.Open(path, FileViewReason.ToRead);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        return _harness.Ui.Run(() => _harness.Dialogs.Current!);
    }

    [Fact]
    public async Task A_file_opens_in_the_files_dialog_titled_with_its_path_in_mono()
    {
        Files.Set(Id, "docs/plan.md", new FileViewText("# Plan", IsMarkdown: true));

        DialogRequest dialog = await OpenedAsync("docs/plan.md");

        (dialog.Title, dialog.Width, dialog.LiteralTitle).ShouldBe(("docs/plan.md", DialogWidth.File, true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_dialog_holds_the_files_text_read_only_the_same_way_markdown_or_not(bool markdown)
    {
        // DQ-198: every file, Markdown or not, has its raw text in one look; DQ-544 adds the drawn one beside it.
        Files.Set(Id, "notes", new FileViewText("line one\nline two", markdown));

        DialogRequest dialog = await OpenedAsync("notes");

        dialog.File!.Lines.Select(line => line.Text).ShouldBe(["line one", "line two"]);
    }

    [Fact]
    public async Task The_file_view_is_marked_read_only()
    {
        Files.Set(Id, "docs/plan.md", new FileViewText("# Plan", IsMarkdown: true));

        DialogRequest dialog = await OpenedAsync("docs/plan.md");

        dialog.TitleMark.ShouldBe("Read-only");
    }

    [Fact]
    public async Task Its_one_button_is_Close_which_Escape_also_gives()
    {
        Files.Set(Id, "docs/plan.md", new FileViewText("# Plan", IsMarkdown: true));

        DialogRequest dialog = await OpenedAsync("docs/plan.md");

        (dialog.Buttons.Single(), dialog.FocusedButton, dialog.CancelButton).ShouldBe((new DialogButton("Close", DialogButtonKind.Ghost), 0, 0));
    }

    [Fact]
    public async Task The_engine_is_asked_for_the_path_in_this_thread()
    {
        await OpenedAsync("src/a.cs");

        Files.Reads.ShouldBe([(Id, "src/a.cs")]);
    }

    [Theory]
    [InlineData(FileViewRefusal.OutsideThread, "This file is outside the thread's folder, so Saffron won't open it.")]
    [InlineData(FileViewRefusal.Missing, "There's no file at this path any more.")]
    [InlineData(FileViewRefusal.TooLarge, "This file is larger than 2 MiB, too large to open here.")]
    [InlineData(FileViewRefusal.NotText, "This file isn't text, so Saffron can't show it.")]
    [InlineData(FileViewRefusal.NotAFile, "This isn't a regular file, so Saffron won't open it.")]
    [InlineData(FileViewRefusal.NotAllowed, "Saffron isn't allowed to read this file.")]
    [InlineData(FileViewRefusal.Folder, "This is a folder, not a file.")]
    public async Task A_refused_path_says_why_in_one_sentence_under_the_path(FileViewRefusal reason, string sentence)
    {
        Files.Set(Id, "../secrets/.env", new FileViewRefused(reason));

        DialogRequest dialog = await OpenedAsync("../secrets/.env");

        (dialog.Title, dialog.LiteralTitle, dialog.Width, dialog.File, dialog.Body.Single().Text).ShouldBe(
            ("../secrets/.env", true, DialogWidth.Standard, (DialogFile?)null, sentence));
    }

    [Fact]
    public async Task A_refusal_closes_with_Close()
    {
        Files.Set(Id, "x", new FileViewRefused(FileViewRefusal.TooLarge));

        DialogRequest dialog = await OpenedAsync("x");

        (dialog.Buttons.Single().Text, dialog.CancelButton).ShouldBe(("Close", 0));
    }

    [Fact]
    public async Task Escape_closes_the_file_view()
    {
        Files.Set(Id, "docs/plan.md", new FileViewText("# Plan", IsMarkdown: true));
        await OpenedAsync("docs/plan.md");

        _harness.Ui.Run(() => _harness.Keyboard.Press(Escape)).ShouldBeTrue();

        _harness.Ui.Run(() => _harness.Dialogs.Current).ShouldBeNull();
    }

    [Fact]
    public async Task Tab_reaches_Close_and_stays_in_the_dialog()
    {
        Files.Set(Id, "docs/plan.md", new FileViewText("# Plan", IsMarkdown: true));
        await OpenedAsync("docs/plan.md");

        _harness.Ui.Run(() => _harness.Keyboard.Press(Tab)).ShouldBeTrue();

        _harness.Ui.Run(() => (_harness.Dialogs.Current is not null, _harness.Dialogs.FocusIndex)).ShouldBe((true, 0));
    }

    [Theory]
    [InlineData(900, 665)]
    [InlineData(640, 457)]
    public void The_text_scrolls_inside_a_dialog_at_most_80_percent_of_the_window_high(double window, double text)
    {
        // DQ-193: 80% of the window, less the header (12 + 28 + 12), its 1 px rule and the box's two 1 px borders.
        Metrics.FileView.TextMaxHeight(window).ShouldBe(text, 0.01);
    }

    [Theory]
    [InlineData(120, 900, 120)]
    [InlineData(5000, 900, 665)]
    [InlineData(5000, 640, 457)]
    public void The_text_is_as_tall_as_its_lines_up_to_the_cap(double lines, double window, double text)
    {
        // Review of ce688fc, the blocker: the list is given a height, never left to the stack.
        Metrics.FileView.TextHeight(lines, window).ShouldBe(text, 0.01);
    }

    [Fact]
    public void A_files_lines_are_its_rows_with_no_empty_row_after_a_final_line_end()
    {
        FileViewSentences.LinesOf("one\n\nthree\n").ShouldBe([new FileLine("one"), new FileLine(string.Empty), new FileLine("three")]);
    }

    [Fact]
    public void A_line_longer_than_the_cap_is_cut_and_says_how_much_is_not_shown()
    {
        // M-3 (ADR 0033's precedent): a 2 MiB line is never one label on the UI thread.
        string line = new('a', FileViewSentences.MaxLineCharacters + 1500);

        FileViewSentences.LinesOf(line).ShouldBe([new FileLine(new string('a', FileViewSentences.MaxLineCharacters) + "…1,500 more characters", CutCharacters: 1500)]);
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        string line = new string('a', FileViewSentences.MaxLineCharacters - 1) + "\U0001F600" + "b";

        FileViewSentences.LinesOf(line).Single().Text.ShouldBe(new string('a', FileViewSentences.MaxLineCharacters - 1) + "…3 more characters");
    }

    [Fact]
    public void The_largest_file_the_engine_reads_is_rows_none_longer_than_the_cap()
    {
        // Review of ce688fc, Major 4: 2 MiB becomes rows a virtual list draws a screenful of, never one label.
        IReadOnlyList<FileLine> rows = FileViewSentences.LinesOf(Fixtures.FileViewLargeText);

        (rows.Skip(1).Max(row => row.Text.Length), rows[0].Text, rows.Count).ShouldBe(
            (80, new string('a', FileViewSentences.MaxLineCharacters) + "…1,046,575 more characters", 12947));
    }

    [Fact]
    public void A_cut_line_ends_itself_with_an_ellipsis_and_the_count_left_in_thousands()
    {
        // DQ-198: the cut ends the line, not a row of its own.
        FileViewSentences.LinesOf(new string('a', FileViewSentences.MaxLineCharacters + 12345)).Single().Text.ShouldEndWith("a…12,345 more characters");
    }

    [Fact]
    public async Task The_scroll_keys_scroll_the_file_while_it_shows()
    {
        Files.Set(Id, "docs/plan.md", new FileViewText("# Plan", IsMarkdown: true));
        await OpenedAsync("docs/plan.md");
        List<ListKey> scrolled = [];
        _harness.Dialogs.ScrollRequested += scrolled.Add;

        string[] keys = [KeyboardStop.PageDown, KeyboardStop.PageUp, KeyboardStop.Home, KeyboardStop.End, KeyboardStop.Down, KeyboardStop.Up];
        _harness.Ui.Run(() => keys.All(key => _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, key)))).ShouldBeTrue();

        scrolled.ShouldBe([ListKey.PageDown, ListKey.PageUp, ListKey.Home, ListKey.End, ListKey.LineDown, ListKey.LineUp]);
    }

    [Fact]
    public async Task The_dialog_host_moves_the_files_list_for_each_scroll_key()
    {
        // Re-review of stream D, 1: the presenter's ScrollRequested reaches the host's list.
        Files.Set(Id, "docs/plan.md", new FileViewText("# Plan\nline two", IsMarkdown: true));
        DialogHost host = _harness.Ui.Run(() => new DialogHost { Presenter = _harness.Dialogs });
        await OpenedAsync("docs/plan.md");
        VirtualList list = _harness.Ui.Run(() => host.FileList).ShouldNotBeNull();
        List<ListKey> asked = [];
        list.KeyAsked += asked.Add;

        _harness.Ui.Run(() => _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyboardStop.PageDown))
            && _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyboardStop.Home)));

        asked.ShouldBe([ListKey.PageDown, ListKey.Home]);
    }

    [Fact]
    public async Task Once_every_line_is_measured_the_text_is_as_tall_as_its_lines()
    {
        // Feature 0033, AC-3: the list is sized from the extent after the last line's height is in, not before it.
        Files.Set(Id, "report.md", new FileViewText(string.Join('\n', Enumerable.Range(0, 10).Select(number => "line " + number)), IsMarkdown: true));
        DialogHost host = _harness.Ui.Run(() => new DialogHost { Presenter = _harness.Dialogs });
        await OpenedAsync("report.md");

        (double asked, double extent) = _harness.Ui.Run(() =>
        {
            VirtualList list = host.FileList!;
            list.RowTemplate = new MeasuredLines();
            ((IView)host).Arrange(new Rect(0, 0, 1440, 900));
            LaidOut.Attach(list);
            ((IView)list).Measure(Metrics.FileView.LeastWidth, list.HeightRequest);
            ((IView)list).Arrange(new Rect(0, 0, Metrics.FileView.LeastWidth, list.HeightRequest));
            return (list.HeightRequest, list.Extent);
        });

        asked.ShouldBe(extent);
    }

    [Fact]
    public async Task A_dialog_with_no_file_leaves_the_scroll_keys_alone()
    {
        Files.Set(Id, "x", new FileViewRefused(FileViewRefusal.TooLarge));
        await OpenedAsync("x");

        _harness.Ui.Run(() => _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyboardStop.PageDown))).ShouldBeFalse();
    }

    [Fact]
    public async Task A_second_open_while_one_shows_is_ignored()
    {
        Files.Set(Id, "a.md", new FileViewText("a", IsMarkdown: true));
        FileViewer viewer = new(_harness.Services, Id, _ => false, copy: null, CancellationToken.None);
        viewer.Open("a.md", FileViewReason.ToRead);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        viewer.Open("b.md", FileViewReason.ToRead);

        Files.Reads.Select(read => read.Path).ShouldBe(["a.md"]);
    }

    [Fact]
    public async Task The_read_is_cancelled_when_the_thread_view_goes()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.RunViewStages);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);
        harness.Ui.Post(() => thread.Strip.OpenReportCommand.Execute(null));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Post(thread.Dispose);

        harness.World.Files.LastToken.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public async Task A_read_that_fails_shows_a_refusal_not_nothing()
    {
        Files.Fail(Id, "broken.md");

        DialogRequest dialog = await OpenedAsync("broken.md");

        dialog.Body.Single().Text.ShouldBe("This file isn't text, so Saffron can't show it.");
    }

    [Fact]
    public async Task A_path_on_a_sign_off_card_that_arrives_after_the_thread_shows_opens_in_the_file_view()
    {
        // Review of ce688fc, Major 1: the live card, not the one in the first snapshot.
        ThreadHeader header = new(Id, "Build", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Gate, CanPause: true);
        ComposerState waiting = new(SendBlock.AwaitingApproval, []);
        ThreadItem[] items = [new UserMessageItem(1, "Plan it.")];
        GateCard gate = new(9, "brief_ok", [new ReturnedField("plan", ReturnedValueKind.Paths, ["docs/plan.md"], PathLines: 1)], [GateAnswers.Accept]);
        _harness.World.Threads.AddThread(header, items, waiting);
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, items, 1, HasOlder: false, waiting))])));

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new GateCardChanged(gate)])));
        await _harness.Ui.Until(() => thread.Rows.Count > 0 && thread.Rows[^1] is GateCardRow);
        PathLink link = _harness.Ui.Run(() => ((GateCardRow)thread.Rows[^1]).Fields.Single().Links.Single());
        _harness.Ui.Post(() => link.OpenCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        _harness.Ui.Run(() => _harness.Dialogs.Current!.Title).ShouldBe("docs/plan.md");
    }

    [Fact]
    public async Task Open_report_becomes_possible_when_a_report_arrives_after_the_strip()
    {
        // Review of ce688fc, Major 2.
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.StripView);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);
        bool before = harness.Ui.Run(() => thread.Strip.OpenReportCommand.CanExecute(null));
        bool changed = false;
        harness.Ui.Run(() =>
        {
            thread.Strip.OpenReportCommand.CanExecuteChanged += (_, _) => changed = true;
            return true;
        });

        harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.RunViewStages);
        await harness.Ui.Until(() => thread.Strip.HasReport);

        (before, changed, harness.Ui.Run(() => thread.Strip.OpenReportCommand.CanExecute(null))).ShouldBe((false, true, true));
    }

    [Fact]
    public void A_path_field_is_a_link_per_path()
    {
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, ["src/a.cs", "b.md"], PathLines: 2), FileViewReason.ToRead, (_, _) => { });

        field.Links.Select(link => link.Path).ShouldBe(["src/a.cs", "b.md"]);
    }

    [Fact]
    public void Only_the_lines_core_marks_as_paths_are_links_not_the_count_line()
    {
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, ["src/a.cs", "And 10 more."], PathLines: 1), FileViewReason.ToRead, (_, _) => { });

        field.Links.Select(link => link.Path).ShouldBe(["src/a.cs"]);
    }

    [Fact]
    public void A_link_is_named_for_its_path()
    {
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, ["src/a.cs"], PathLines: 1), FileViewReason.ToRead, (_, _) => { });

        field.Links.Single().AccessibleName.ShouldBe("src/a.cs");
    }

    [Fact]
    public void Activating_a_link_opens_its_path()
    {
        List<string> opened = [];
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, ["src/a.cs", "b.md"], PathLines: 2), FileViewReason.ToRead, (path, _) => opened.Add(path));

        field.Links[1].OpenCommand.Execute(null);

        opened.ShouldBe(["b.md"]);
    }

    [Theory]
    [InlineData(ReturnedValueKind.Text)]
    [InlineData(ReturnedValueKind.List)]
    [InlineData(ReturnedValueKind.Value)]
    public void A_field_that_is_not_a_path_has_no_links(ReturnedValueKind kind)
    {
        ReturnedFieldRow field = new(new ReturnedField("summary", kind, ["src/a.cs"], PathLines: 1), FileViewReason.ToRead, (_, _) => { });

        field.Links.ShouldBeEmpty();
    }

    [Fact]
    public void A_path_field_the_reply_left_out_has_no_links()
    {
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, [], IsReturned: false), FileViewReason.ToRead, (_, _) => { });

        field.Links.ShouldBeEmpty();
    }

    [Fact]
    public void The_link_control_is_a_link_button_named_for_its_path()
    {
        ContentButton link = PathLinkButton.Create("docs/plans/provider-interface.md", command: null);

        (link.Variant, SemanticProperties.GetDescription(link), link.Content.ShouldBeOfType<LinkFace>().Text).ShouldBe(
            (ButtonVariant.Link, "docs/plans/provider-interface.md", "docs/plans/provider-interface.md"));
    }

    [Fact]
    public async Task A_path_in_the_returned_block_opens_in_the_file_view()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadReturned)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<ReturnedRow>().Any());
        PathLink link = harness.Ui.Run(() => thread.Rows.Rows.OfType<ReturnedRow>().First().Fields.Single(field => field.Name == "files").Links[0]);

        harness.Ui.Post(() => link.OpenCommand.Execute(null));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        (harness.Ui.Run(() => harness.Dialogs.Current!.Title), harness.World.Files.Reads.Single()).ShouldBe(("src/core/session.ts", (Fixtures.MainThread, "src/core/session.ts")));
    }

    [Fact]
    public async Task A_path_on_the_sign_off_card_opens_in_the_file_view()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.GateWaiting)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Rows.Count > 0 && thread.Rows[^1] is GateCardRow);
        PathLink link = harness.Ui.Run(() => ((GateCardRow)thread.Rows[^1]).Fields.Single(field => field.Name == "architect.files").Links.Single());

        harness.Ui.Post(() => link.OpenCommand.Execute(null));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Run(() => harness.Dialogs.Current!.Title).ShouldBe("docs/plans/provider-interface.md");
    }

    [Fact]
    public async Task A_path_in_a_stages_result_opens_in_the_file_view()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        StageDetail detail = Fixtures.ReviewerRoundOne with
        {
            Result = new ReturnedItem(14, [new ReturnedField("plan", ReturnedValueKind.Paths, ["docs/plans/provider-interface.md"], PathLines: 1)]),
        };
        harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.RunViewStages);
        harness.World.Stages.PublishDetail(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, detail);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);
        harness.Ui.Post(() => thread.OpenStages(Fixtures.ReviewerRoundOneKey));
        await harness.Ui.Until(() => thread.Stages.Detail is { HasFields: true });
        PathLink link = harness.Ui.Run(() => thread.Stages.Detail!.Fields.Single().Links.Single());

        harness.Ui.Post(() => link.OpenCommand.Execute(null));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Run(() => harness.Dialogs.Current!.Title).ShouldBe("docs/plans/provider-interface.md");
    }

    [Fact]
    public async Task The_file_view_fixtures_open_the_sign_off_cards_plan_as_markdown_and_refused()
    {
        FakeWorld shown = Fixtures.Create(Fixtures.FileView)!;
        FakeWorld refused = Fixtures.Create(Fixtures.FileViewRefused)!;

        FileViewResult text = await shown.Files.ReadForViewAsync(Fixtures.MainThread, Fixtures.FileViewPath, CancellationToken.None);
        FileViewResult refusal = await refused.Files.ReadForViewAsync(Fixtures.MainThread, Fixtures.FileViewPath, CancellationToken.None);

        (text.ShouldBeOfType<FileViewText>().IsMarkdown, refusal, Fixtures.Names.Contains(Fixtures.FileView), Fixtures.Names.Contains(Fixtures.FileViewRefused))
            .ShouldBe((true, new FileViewRefused(FileViewRefusal.OutsideThread), true, true));
    }

    [Fact]
    public async Task Open_report_cannot_run_before_a_report_is_written()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.StripView);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);

        harness.Ui.Run(() => thread.Strip.OpenReportCommand.CanExecute(null)).ShouldBeFalse();
    }

    [Fact]
    public async Task Open_report_opens_the_report_in_the_file_view()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.RunViewStages);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);

        harness.Ui.Post(() => thread.Strip.OpenReportCommand.Execute(null));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        (harness.Ui.Run(() => harness.Dialogs.Current!.Title), harness.World.Files.Reads.Single().Path).ShouldBe(
            (".saffron/reports/provider-interface.md", ".saffron/reports/provider-interface.md"));
    }

    /// <summary>Lines that measure to a height other than the file view's estimate, as the platform's labels do.</summary>
    private sealed class MeasuredLines : IVirtualRowTemplate
    {
        public object KeyOf(object row) => "line";

        public View Create(object key) => new Line();

        private sealed class Line : ContentView
        {
            protected override Size MeasureOverride(double widthConstraint, double heightConstraint) => new(widthConstraint, 22);
        }
    }
}
