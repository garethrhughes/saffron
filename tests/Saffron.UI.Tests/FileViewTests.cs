using Microsoft.Maui.Controls;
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
        FileViewer viewer = new(_harness.Services, Id);
        _ = viewer.OpenAsync(path);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        return _harness.Ui.Run(() => _harness.Dialogs.Current!);
    }

    [Fact]
    public async Task A_file_opens_in_a_720_wide_dialog_titled_with_its_path_in_mono()
    {
        Files.Set(Id, "docs/plan.md", new FileViewText("# Plan", IsMarkdown: true));

        DialogRequest dialog = await OpenedAsync("docs/plan.md");

        (dialog.Title, dialog.Width, dialog.LiteralTitle).ShouldBe(("docs/plan.md", DialogWidth.File, true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_dialog_holds_the_files_text_read_only_and_says_whether_it_is_markdown(bool markdown)
    {
        Files.Set(Id, "notes", new FileViewText("line one\nline two", markdown));

        DialogRequest dialog = await OpenedAsync("notes");

        dialog.File.ShouldBe(new DialogFile("line one\nline two", markdown));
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
    [InlineData(FileViewRefusal.NotAFile, "This file isn't text, so Saffron can't show it.")]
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

    [Fact]
    public void A_path_field_is_a_link_per_path()
    {
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, ["src/a.cs", "b.md"]), _ => { });

        field.Links.Select(link => link.Path).ShouldBe(["src/a.cs", "b.md"]);
    }

    [Fact]
    public void A_link_is_named_for_its_path()
    {
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, ["src/a.cs"]), _ => { });

        field.Links.Single().AccessibleName.ShouldBe("src/a.cs");
    }

    [Fact]
    public void Activating_a_link_opens_its_path()
    {
        List<string> opened = [];
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, ["src/a.cs", "b.md"]), opened.Add);

        field.Links[1].OpenCommand.Execute(null);

        opened.ShouldBe(["b.md"]);
    }

    [Theory]
    [InlineData(ReturnedValueKind.Text)]
    [InlineData(ReturnedValueKind.List)]
    [InlineData(ReturnedValueKind.Value)]
    public void A_field_that_is_not_a_path_has_no_links(ReturnedValueKind kind)
    {
        ReturnedFieldRow field = new(new ReturnedField("summary", kind, ["src/a.cs"]), _ => { });

        field.Links.ShouldBeEmpty();
    }

    [Fact]
    public void A_path_field_the_reply_left_out_has_no_links()
    {
        ReturnedFieldRow field = new(new ReturnedField("files", ReturnedValueKind.Paths, [], IsReturned: false), _ => { });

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
            Result = new ReturnedItem(14, [new ReturnedField("plan", ReturnedValueKind.Paths, ["docs/plans/provider-interface.md"])]),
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
}
