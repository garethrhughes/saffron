using System.Reflection;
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
/// Feature 0050, section 5: a Markdown file is drawn as a reply is, or shown as its source, by why it is opened; its links ask first; and the dialog is as wide as the window lets
/// it be.
/// </summary>
public sealed class FormattedFileViewTests : IDisposable
{
    private const string Plan = "docs/plan.md";
    private static readonly ThreadId Id = new("t1");
    private static readonly TextLink Guide = new("https://docs.example.com/guide", "docs.example.com") { IsEncrypted = true };

    private static readonly FileViewText Markdown = new("# Plan\n\nRead [the guide](https://docs.example.com/guide).\n\nThe end.", IsMarkdown: true)
    {
        Blocks =
        [
            new TextBlock(TextBlockKind.Heading, [new TextSpan("Plan")], Level: 1),
            new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Read "), new TextSpan("the guide", Link: Guide), new TextSpan(".")]),
            new TextBlock(TextBlockKind.Paragraph, [new TextSpan("The end.")]),
        ],
    };

    private readonly Harness _harness = new();
    private readonly DialogHost _host;

    public FormattedFileViewTests()
    {
        ManualDispatch.Begin();
        _host = new DialogHost { Presenter = _harness.Dialogs };
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _harness.Dispose();

    private FileSwitch? Switch => Parts().OfType<FileSwitch>().SingleOrDefault();

    private IEnumerable<IVisualTreeElement> Parts() => ((IVisualTreeElement)_host).GetVisualTreeDescendants();

    private bool Press(string key, KeyModifiers modifiers = KeyModifiers.None) => _harness.Keyboard.Press(new KeyChord(modifiers, key));

    private void LayOut(double width = 1440, double height = 900)
    {
        ManualDispatch.Pump();
        LaidOut.Attach(_host);
        for (int pass = 0; pass < 2; pass++)
        {
            _ = ((IView)_host).Measure(width, height);
            ((IView)_host).Arrange(new Rect(0, 0, width, height));
            ManualDispatch.Pump();
        }
    }

    /// <summary>Shows the file as the viewer has it shown; what a press on a link gave is in the list.</summary>
    private List<(TextLink Link, string Text)> Show(FileViewText file, bool startsFormatted = true)
    {
        List<(TextLink, string)> pressed = [];
        _ = _harness.Dialogs.ShowAsync(FileViewSentences.DialogFor(Plan, file, startsFormatted, (link, text) => pressed.Add((link, text))));
        LayOut();
        return pressed;
    }

    private static async Task<DialogRequest> OpenedAsync(FileViewReason reason, FileViewText file, bool isOnWaitingCard = false)
    {
        using Harness harness = new();
        harness.World.Files.Set(Id, Plan, file);
        new FileViewer(harness.Services, Id, _ => isOnWaitingCard, copy: null, Token).Open(Plan, reason);
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        return harness.Ui.Run(() => harness.Dialogs.Current!);
    }

    [Theory]
    [InlineData(FileViewReason.ToRead, false, false, true)]
    [InlineData(FileViewReason.ToJudge, false, false, false)]
    [InlineData(FileViewReason.ToRead, true, false, false)]
    [InlineData(FileViewReason.ToRead, false, true, false)]
    public async Task Only_a_file_opened_to_be_read_starts_drawn(FileViewReason reason, bool isOnWaitingCard, bool instructsAgents, bool isDrawn)
    {
        // AC-11a, 1 to 4.
        DialogRequest dialog = await OpenedAsync(reason, Markdown with { InstructsAgents = instructsAgents }, isOnWaitingCard);

        dialog.Check.ShouldNotBeNull().IsChecked.ShouldBe(isDrawn);
    }

    [Fact]
    public void Whoever_opens_a_file_says_why()
    {
        // AC-11: no default anywhere on the way.
        ParameterInfo[] reasons =
        [
            .. new[] { typeof(FileViewer), typeof(PathLink), typeof(ReturnedFieldRow) }
                .SelectMany(type => type.GetMethods().Cast<MethodBase>().Concat(type.GetConstructors())).SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.ParameterType == typeof(FileViewReason)),
        ];

        (reasons.Length, reasons.Any(parameter => parameter.HasDefaultValue)).ShouldBe((3, false));
    }

    [Theory]
    [InlineData("plan", FileViewReason.ToRead)]
    [InlineData("verdict", FileViewReason.ToJudge)]
    [InlineData("Findings", FileViewReason.ToJudge)]
    public void A_steps_result_is_read_and_a_reviews_is_judged(string other, FileViewReason reason)
    {
        List<(string, FileViewReason)> opened = [];
        ReturnedRow row = new(
            new ReturnedItem(1, [new ReturnedField(other, ReturnedValueKind.Value, ["x"]), new ReturnedField("files", ReturnedValueKind.Paths, [Plan], PathLines: 1)], "{}"),
            openPath: (path, why) => opened.Add((path, why)));

        row.Fields[1].Links.Single().OpenCommand.Execute(null);

        opened.ShouldBe([(Plan, reason)]);
    }

    [Fact]
    public async Task A_path_on_the_sign_off_card_starts_on_its_source()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.GateWaiting)!);
        harness.World.Files.Set(Fixtures.MainThread, Fixtures.FileViewPath, Markdown);
        ThreadViewModel thread = await WaitingAsync(harness);
        PathLink link = harness.Ui.Run(() => ((GateCardRow)thread.Rows[^1]).Fields.Single(field => field.Name == "architect.files").Links.Single());

        harness.Ui.Post(() => link.OpenCommand.Execute(null));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Run(() => harness.Dialogs.Current!.Check!.IsChecked).ShouldBeFalse();
    }

    [Fact]
    public async Task A_waiting_card_that_shows_the_files_name_in_any_way_is_known()
    {
        // AC-11a, 3: the card says docs/plans/provider-interface.md.
        using Harness harness = new(Fixtures.Create(Fixtures.GateWaiting)!);
        ThreadViewModel thread = await WaitingAsync(harness);

        string[] paths = ["docs/plans/provider-interface.md", "/work/docs/plans/Provider-Interface.md", "docs/other.md", ""];
        harness.Ui.Run(() => paths.Select(thread.IsOnWaitingCard).ToArray()).ShouldBe([true, true, false, false]);
    }

    [Fact]
    public async Task So_is_an_approval_whose_command_names_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WaitingApproval)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.ScriptedThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<ApprovalCardRow>().Any());
        string word = harness.Ui.Run(() => thread.Rows.Rows.OfType<ApprovalCardRow>().Single().Card.Input.Split(' ')[^1]);

        harness.Ui.Run(() => (thread.IsOnWaitingCard("folder/" + word), thread.IsOnWaitingCard("folder/no-such-name.md"))).ShouldBe((true, false));
    }

    private static async Task<ThreadViewModel> WaitingAsync(Harness harness)
    {
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Rows.Count > 0 && thread.Rows[^1] is GateCardRow);
        return thread;
    }

    [Fact]
    public void Only_a_markdown_file_has_the_switch()
    {
        Show(new FileViewText("text", IsMarkdown: false));

        Switch.ShouldBeNull();
    }

    [Theory]
    [InlineData(FileNotFormatted.TooManyBlocks, "This file has more than 5,000 parts, so only its source is shown.")]
    [InlineData(FileNotFormatted.LongLine, "This file has a line of more than 2,000 characters, so only its source is shown.")]
    [InlineData(FileNotFormatted.LargeBlock, "This file has a part of more than 30,000 characters, so only its source is shown.")]
    [InlineData(FileNotFormatted.NotRead, "Saffron couldn't read this file as Markdown, so only its source is shown.")]
    public void One_too_large_to_draw_is_its_source_says_why_and_dims_the_switch(FileNotFormatted reason, string sentence)
    {
        Show(new FileViewText("# Plan", IsMarkdown: true) { NotFormatted = reason });

        Parts().OfType<Label>().ShouldContain(label => label.Text == sentence);
        (Switch.ShouldNotBeNull().IsEnabled, DesignId.GetId(_host.FileList!)).ShouldBe((false, DialogHost.FileTextId));
    }

    [Fact]
    public void Left_and_right_choose_enter_turns_it_and_each_form_is_a_list_of_its_own()
    {
        Show(Markdown);
        VirtualList drawn = _host.FileList!;
        DesignId.GetId(drawn).ShouldBe(DialogHost.FileFormattedId);
        Press(KeyNames.Tab, KeyModifiers.Shift);
        while (!_harness.Dialogs.CheckFocused)
        {
            Press(KeyNames.Tab, KeyModifiers.Shift).ShouldBeTrue();
        }

        Press(KeyboardStop.Right).ShouldBeTrue();
        LayOut();
        VirtualList source = _host.FileList!;
        (DesignId.GetId(source), source.IsVisible, drawn.IsVisible, SemanticProperties.GetDescription(Switch!)).ShouldBe((DialogHost.FileTextId, true, false, "Show as: Source"));
        Press(KeyboardStop.Right);
        _host.FileList.ShouldBe(source, "Right again is no turn");

        Press(KeyNames.Enter).ShouldBeTrue();
        (_host.FileList, SemanticProperties.GetDescription(Switch!)).ShouldBe((drawn, "Show as: Formatted"));
    }

    [Fact]
    public void The_word_that_was_pressed_is_the_one_that_shows_and_the_switch_has_the_keyboard()
    {
        Show(Markdown);
        foreach (string word in new[] { FileViewSentences.Source, FileViewSentences.Formatted })
        {
            Parts().OfType<ContentButton>().Single(button => DesignId.GetId(button) == "button:" + word).Activate();

            ContentButton[] words = [.. ((IVisualTreeElement)Switch!).GetVisualTreeDescendants().OfType<ContentButton>()];
            words.Select(button => (((Label)((Border)button.Content!).Content!).Text == word, SemanticProperties.GetDescription(button).EndsWith("selected", StringComparison.Ordinal)))
                .ShouldAllBe(shown => shown.Item1 == shown.Item2);
            _harness.Dialogs.CheckFocused.ShouldBeTrue();
        }
    }

    [Theory]
    [InlineData(1440, 1152, 768)]
    [InlineData(1000, 800, 768)]
    [InlineData(960, 768, 766)]
    [InlineData(2560, 1200, 768)]
    [InlineData(700, 668, 666)]
    public void The_dialog_is_80_percent_of_the_window_and_the_drawn_text_720_in_its_middle(double window, double dialog, double row)
    {
        Show(Markdown);
        LayOut(window);

        Metrics.FileView.WidthIn(window).ShouldBe(dialog, 0.01);
        VirtualList list = _host.FileList!;
        list.Width.ShouldBe(dialog - (2 * Metrics.Dialog.Border), 0.01);
        View first = list.RealisedRows.First().View;
        (first.Width, first.X).ShouldBe((row, Math.Floor((list.Width - row) / 2)));
    }

    [Fact]
    public void Tab_goes_from_the_buttons_to_the_links_in_view_and_enter_is_the_links()
    {
        List<(TextLink Link, string Text)> pressed = Show(Markdown);
        ContentButton stop = Parts().OfType<ContentButton>().Single(button => button.IsLink && button.IsVisible);

        for (int tab = 0; tab < 4 && !_harness.Dialogs.IsInText; tab++)
        {
            Press(KeyNames.Tab).ShouldBeTrue();
        }

        _harness.Dialogs.IsInText.ShouldBeTrue();
        (_harness.Dialogs.CheckFocused, _harness.Dialogs.FocusIndex).ShouldBe((false, -1));
        Press(KeyNames.Enter).ShouldBeFalse("it goes on to the link that has the keyboard");
        stop.Activate();
        pressed.ShouldBe([(Guide, "the guide")]);

        Press(KeyNames.Tab).ShouldBeTrue();
        _harness.Dialogs.IsInText.ShouldBeFalse("after the last link, round to the first of the dialog's own");
    }

    [Fact]
    public async Task A_link_asks_first_and_then_the_file_is_back_as_it_was_left()
    {
        using Harness harness = new();
        harness.World.Files.Set(Id, Plan, Markdown);
        FileViewer viewer = new(harness.Services, Id, _ => false, harness.Copied.Add, Token);
        viewer.Open(Plan, FileViewReason.ToRead);
        await harness.Ui.Until(() => harness.Dialogs.Current?.File is not null);

        harness.Ui.Post(() => harness.Dialogs.Current!.File!.OpenLink!(Guide, "the guide"));
        await harness.Ui.Until(() => harness.Dialogs.Current is { File: null });
        harness.Ui.Run(() => string.Concat(harness.Dialogs.Current!.Body.Select(run => run.Text))).ShouldBe(ReplyLinkSentences.WhatTheSiteGetsOfFile);
        harness.Links.Opened.ShouldBeEmpty();

        harness.Ui.Post(harness.Dialogs.Cancel);
        await harness.Ui.Until(() => harness.Dialogs.Current?.File is not null);
        harness.Ui.Run(() => (harness.Dialogs.Current!.Title, harness.Dialogs.IsChecked)).ShouldBe((Plan, true));
        harness.World.Files.Reads.Count.ShouldBe(1, "it isn't read again");
        harness.Links.Opened.ShouldBeEmpty();
    }

    [Fact]
    public void The_sentence_of_a_files_link_says_what_its_address_can_hold() =>
        ReplyLinkSentences.WhatTheSiteGetsOfFile.ShouldBe("This link is in the file. The site gets everything in this address, which can include text from your files or this thread.");

    [Theory]
    [InlineData("docs/plan.md", "deploy.md", "deploy.md", false)]
    [InlineData("docs/plan.md", "deploy.md", "plan.md", false)]
    [InlineData("docs/plan.md", "deploy.md", "other.md", true)]
    [InlineData("docs/plan.md", null, "deploy.md", true)]
    public async Task A_card_that_names_the_file_by_either_of_its_names_makes_it_start_on_its_source(string asked, string? opened, string onCard, bool isDrawn)
    {
        // AC-11a, 3: a symbolic link has the name that was asked for and that of the file it leads to.
        using Harness harness = new();
        harness.World.Files.Set(Id, asked, Markdown with { OpenedName = opened });
        List<bool> onUi = [];
        FileViewer viewer = new(harness.Services, Id, OnUi, copy: null, Token);
        harness.Ui.Post(() => viewer.Open(asked, FileViewReason.ToRead));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Run(() => harness.Dialogs.Current!.Check!.IsChecked).ShouldBe(isDrawn);
        onUi.ShouldAllBe(static on => on);

        bool OnUi(string path)
        {
            onUi.Add(harness.Ui.IsPosting);
            return path.EndsWith(onCard, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_card_that_comes_while_the_file_is_read_counts_too()
    {
        using Harness harness = new();
        bool isOnCard = false;
        harness.World.Files.Set(Id, Plan, Markdown);
        harness.World.Files.OnRead = () => isOnCard = true;
        new FileViewer(harness.Services, Id, _ => isOnCard, copy: null, Token).Open(Plan, FileViewReason.ToRead);
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Run(() => harness.Dialogs.Current!.Check!.IsChecked).ShouldBeFalse();
    }

    [Fact]
    public void No_text_of_a_file_is_in_what_its_records_print()
    {
        DialogRequest dialog = FileViewSentences.DialogFor(Plan, Markdown, startsFormatted: true);

        Markdown.ToString().ShouldNotContain("guide");
        dialog.File!.ToString().ShouldNotContain("guide");
        (Markdown with { OpenedName = "secret.md" }).ToString().ShouldNotContain("secret");
    }

    [Fact]
    public void Nothing_of_a_request_that_waits_is_in_what_its_record_prints()
    {
        WaitingRequest request = new(7, IsApproval: true, "Run this command?", "curl --header token", IsLiteral: true);

        request.ToString().ShouldBe("WaitingRequest");
        $"{request}".ShouldNotContain("curl");
    }
}
