using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;
using static Saffron.UI.Tests.Selecting.SelectionBench;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-4: what is copied is the string that a label draws, for each kind of row at each width; and a label draws no letters but those selected.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class DrawnTextTests : IDisposable
{
    private static readonly TextLink Link = new("https://example.test/a", "example.test", Title: "T");

    static DrawnTextTests() => PopoverHeightTests.Prepare();

    public void Dispose() => KeyboardStop.Reset();

    public static TheoryData<string, double> Rows
    {
        get
        {
            TheoryData<string, double> rows = [];
            foreach (string row in Makers.Keys)
            {
                foreach (double width in new[] { 420.0, 700, 1200 })
                {
                    rows.Add(row, width);
                }
            }

            return rows;
        }
    }

    private static Dictionary<string, Func<TranscriptRow>> Makers { get; } = new()
    {
        ["message"] = () => new UserMessageRow(1, "Do\nit \u202Enow"),
        ["model line"] = () => new ModelLineRow(1, "Claude", "claude-opus-4-1"),
        ["linked"] = () => new AgentBlockRow(1, 0, new TextBlock(TextBlockKind.Paragraph, [new TextSpan("see "), new TextSpan("this", SpanStyle.Strong, Link), new TextSpan(".")])),
        ["link that opens"] = () => new AgentBlockRow(1, 0, new TextBlock(TextBlockKind.Paragraph, [new TextSpan("see "), new TextSpan("this", Link: Link)])) { OpenLink = (_, _) => { } },
        ["item"] = () => Item(1, 0, "one"),
        ["numbered task"] = () => Item(1, 0, "one", "3.", done: true),
        ["code"] = () => new AgentBlockRow(1, 0, new TextBlock(TextBlockKind.Code, [new TextSpan("a = 1\nb = 2")])),
        ["table"] = () => Table(1, ["State", "Means"], ["on", "runs"], ["", "none"]),
        ["streaming"] = () =>
        {
            AgentBlockRow row = new(1, 0, TextBlockKind.Paragraph);
            row.Append("**half");
            return row;
        },
        ["call"] = () => Call(1, new string('x', 300), ToolCallStatus.Failed, new string('y', 300) + "\nlast"),
        ["wide call"] = () => Call(1, string.Concat(Enumerable.Repeat("日本語 👩‍👩‍👧 é ", 30)), ToolCallStatus.Failed, string.Concat(Enumerable.Repeat("漢字", 90))),
        ["path"] = () => new ToolCallRow(new ToolCallItem(1, "Read", ToolKind.File, "src/" + string.Concat(Enumerable.Repeat("folder/", 30)) + "name.ts", ToolCallStatus.Succeeded, null), GroupPosition.Only),
        ["short path"] = () => new ToolCallRow(new ToolCallItem(1, "Read", ToolKind.File, new string('d', 90) + "/name.ts", ToolCallStatus.Succeeded, null), GroupPosition.Only),
        ["network call"] = () => new ToolCallRow(Command(1, "curl " + new string('u', 200)) with { Network = true }, GroupPosition.Only),
        ["running with the terminal's link"] = () => WithLink(CommandState.Running, ToolCallStatus.Running),
        ["failed with the terminal's link"] = () => WithLink(CommandState.Exited, ToolCallStatus.Failed),
        ["done with the terminal's link"] = () => WithLink(CommandState.Exited, ToolCallStatus.Succeeded),
        ["long tool"] = () => new ToolCallRow(new ToolCallItem(1, "mcp__a_very_long_server__and_tool", ToolKind.Other, "x", ToolCallStatus.Succeeded, null), GroupPosition.Only),
        ["opened"] = () => Opened(1, "ls", "a.txt", "", "b.txt"),
        ["refused"] = () => Refused(),
        ["refused, opened"] = () =>
        {
            ToolCallRow row = Refused();
            row.ToggleCommand.Execute(null);
            return row;
        },
        ["allowed for the user"] = () => new ToolCallRow(
            Command(1, "curl https://example.test/a") with { Network = true, Tail = "one\ntwo", Checker = new CheckerNote(CheckerDecision.Allowed, string.Concat(Enumerable.Repeat("The user asked for this list. ", 9)), "example.test, other.test") }, GroupPosition.Only),
        ["refused for the user"] = () => new ToolCallRow(
            Command(1, "rm -rf out", ToolCallStatus.Denied) with { Tail = "Refused for you: It deletes files.", Checker = new CheckerNote(CheckerDecision.Refused, "It deletes files \\u{202E} git ignores.") }, GroupPosition.Only),
        ["opened refusal"] = () =>
        {
            ToolCallRow row = new(
                Command(1, "npm test", ToolCallStatus.Refused) with { Tail = "whole", Why = new WhyLines("One.", "Two."), Opened = new WhyOpened("What the agent was told.", "What it wasn't.\nIn two lines.") }, GroupPosition.Only);
            row.ToggleCommand.Execute(null);
            return row;
        },
        ["a check of several projects, opened"] = () =>
        {
            RegistryUse registries = new(["registry.npmjs.org"], 0, ["telemetry.example.com"], 0);
            CheckCovered covered = new(["Covered: api/."], ["Not covered: web/ (Node), which has no check."]);
            ToolCallItem call = Command(1, "npm test", ToolCallStatus.Failed) with { Tail = "one\ntwo", Network = true, Note = "npm may not have started.", Covered = covered, Registries = registries };
            ToolCallRow row = new(
                call with { CommandOrigin = ProjectCommandOrigin.Detected, CommandName = "check" }, GroupPosition.Only,
                (_, show) => show(new OpenedOutput([new OutputLine("one"), new OutputLine("two")]) { IsCut = true }));
            row.ToggleCommand.Execute(null);
            return row;
        },
        ["deciding for the user"] = () => new ToolCallRow(Command(1, "npm install", ToolCallStatus.Running) with { Checker = new CheckerNote(CheckerDecision.Deciding) }, GroupPosition.Only),
        ["output with its end cut"] = () =>
        {
            ToolCallRow row = new(Command(1, "npm test"), GroupPosition.Only, (_, show) => show(new OpenedOutput([new OutputLine("one"), new OutputLine("two")]) { IsCut = true }));
            row.ToggleCommand.Execute(null);
            return row;
        },
        ["project's command with registries"] = () => new ToolCallRow(
            Command(1, "npm ci") with { CommandOrigin = ProjectCommandOrigin.Repository, CommandName = "setup", Registries = new RegistryUse(["registry.npmjs.org"], 0, ["telemetry.example.com"], 0) }, GroupPosition.Only),
        ["search"] = () => new ToolCallRow(
            new ToolCallItem(1, "Grep", ToolKind.File, "alpha in *", ToolCallStatus.Succeeded, null) { Search = new SearchShown("alpha", " in *", LeavesGitOut: true) }, GroupPosition.Only),
    };

    private static ToolCallRow Refused() => new(
        Command(1, "npm test", ToolCallStatus.Refused) with { Tail = "All of what Saffron said.\nIn two lines.", Why = new WhyLines("The check of its sandbox keeps running out of time.", "Commands can run again 5 minutes after the last check.") },
        GroupPosition.Only);

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_row_copies_what_its_labels_draw(string kind, double width)
    {
        TranscriptRow row = Makers[kind]();
        View view = Laid(row, width);

        PartLabel[] labels = [.. ((IDrawsSelection)view).Texts];
        RowText text = row.TextAt(width)!;

        labels.Select(label => label.Part).ShouldBe(text.Parts.Select(part => part.Id));

        // A part is found by a search that halves, and a selection's ends are compared by it.
        text.Parts.Select(part => part.Id).ShouldBeInOrder(SortDirection.Ascending);
        text.Parts.Select(part => part.Id).ShouldBeUnique();
        labels.Select(TextOf).ShouldBe(text.Parts.Select(part => part.Text));
        labels.Select(label => label.Length).ShouldBe(text.Parts.Select(part => part.Text.Length));
        labels.ShouldAllBe(label => label.Label.IsPartOfSelection);
    }

    /// <summary>A label with less room than was reckoned with would cut again, and draw what isn't copied.</summary>
    [Theory]
    [InlineData("call", 420)]
    [InlineData("call", 733.5)]
    [InlineData("network call", 900)]
    [InlineData("long tool", 700)]
    [InlineData("path", 700)]
    public void A_calls_labels_have_the_room_its_text_was_cut_to(string kind, double width)
    {
        ToolCallRow row = (ToolCallRow)Makers[kind]();
        View view = Laid(row, width);

        foreach (PartLabel label in ((IDrawsSelection)view).Texts)
        {
            double room = label.Part switch
            {
                CallTexts.Name => row.NameWidth,
                CallTexts.Target => CallTexts.TargetRoom(row, width),
                CallTexts.Tail or CallTexts.Tail + 1 => CallTexts.TailRoom(width),
                _ => 0,
            };
            label.Label.Width.ShouldBeGreaterThanOrEqualTo(Math.Floor(room), $"part {label.Part}");
            if (room > 0)
            {
                double size = label.Part is CallTexts.Name or CallTexts.Target ? Metrics.ToolBox.TargetFontSize : Metrics.ToolBox.StatusFontSize;
                (TextOf(label).Length * size * Metrics.ToolBox.MonoAdvanceEm).ShouldBeLessThanOrEqualTo(label.Label.Width + 0.01);
            }
        }
    }

    /// <summary>
    /// The link to the terminal has room of its own only where it always shows (feature 0047, round C); over the end of any other command it takes none. All the room there is
    /// is used, or the row would draw and copy less than it could.
    /// </summary>
    [Theory]
    [InlineData("call", false, 0)]
    [InlineData("running with the terminal's link", true, 1)]
    [InlineData("failed with the terminal's link", true, 1)]
    [InlineData("done with the terminal's link", true, 0)]
    public void A_commands_words_have_all_the_room_the_link_leaves_them(string kind, bool isOffered, int room)
    {
        ToolCallRow row = (ToolCallRow)Makers[kind]();
        View view = Laid(row, 900);

        row.OffersTerminal.ShouldBe(isOffered);
        double target = ((IDrawsSelection)view).Texts.Single(label => label.Part == CallTexts.Target).Label.Width;
        target.ShouldBe(CallTexts.TargetRoom(row, 900), 0.5);
        double without = CallTexts.LineRoom(900) - row.NameWidth - row.StatusWidth - row.NetworkWidth - (2 * Metrics.ToolBox.ColumnGap);
        CallTexts.TargetRoom(row, 900).ShouldBe(without - (room * (row.TerminalWidth + Metrics.ToolBox.ColumnGap)), 0.5);
    }

    [Theory]
    [InlineData("table")]
    [InlineData("call")]
    [InlineData("opened")]
    [InlineData("refused, opened")]
    [InlineData("opened refusal")]
    [InlineData("a check of several projects, opened")]
    [InlineData("output with its end cut")]
    [InlineData("linked")]
    public void A_view_draws_what_its_row_is_told_and_nothing_once_it_has_another(string kind)
    {
        TranscriptRow row = Makers[kind]();
        View view = Laid(row, 700);
        PartLabel[] labels = [.. ((IDrawsSelection)view).Texts];

        row.Selected = new RowSelection(new TextPlace(labels[0].Part, 1), TextPlace.End);

        labels[0].Label.SelectedPart.ShouldBe(labels[0].Length > 1 ? new TextPart(1, labels[0].Length - 1) : null);
        labels[1..].ShouldAllBe(label => label.Length == 0 ? label.Label.SelectedPart == null : label.Label.SelectedPart == new TextPart(0, label.Length));

        TranscriptRow other = Makers[kind]();
        view.BindingContext = other;
        ((IDrawsSelection)view).Texts.ShouldAllBe(label => label.Label.SelectedPart == null);
        row.Selected = null;
        row.Selected = new RowSelection(TextPlace.Start, TextPlace.End);
        ((IDrawsSelection)view).Texts.ShouldAllBe(label => label.Label.SelectedPart == null);
    }

    private static View Laid(TranscriptRow row, double width)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        SeenCard.Lay(view, width);

        // A row that knows its height is laid out again at the width it has now, as a list does.
        ((IView)view).Arrange(new Rect(0, 0, width, view.Height));
        (view as IPartlyShown)?.ShowPart(0, double.PositiveInfinity);
        SeenCard.Lay(view, width);
        return view;
    }

    private static string TextOf(PartLabel part)
    {
        string text = part.Label.FormattedText is { } styled ? string.Concat(styled.Spans.Select(span => span.Text)) : part.Label.Text ?? string.Empty;

        // An empty line of an output is drawn as a space, for its height.
        return part.Length == 0 ? text.Trim() : text;
    }

    private static ToolCallRow WithLink(CommandState state, ToolCallStatus status) => new(
        Command(1, new string('z', 300), status) with { Run = new CommandRun(new string('z', 300), state, state == CommandState.Running ? null : 0, CommandActor.Assistant, ActorName: null) },
        GroupPosition.Only,
        openInTerminal: (_, _) => { });
}
