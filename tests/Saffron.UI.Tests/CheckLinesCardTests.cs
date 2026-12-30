using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0051, AC-13: the card for a check of several projects shows each folder and the line that runs in it, and what runs too because it was allowed before.</summary>
public sealed class CheckLinesCardTests
{
    private static readonly CheckLine Top = new("", ".NET", "dotnet test", ProjectCommandOrigin.Detected);
    private static readonly CheckLine Web = new("web/", "Node", "npm test", ProjectCommandOrigin.Detected);
    private static readonly CheckLine Odd = new("a\\u{202E}b/", "Node", "echo 1\necho 2", ProjectCommandOrigin.User) { MayHoldCodes = true };

    private static ApprovalCardRow Row(CheckLine[] asked, CheckLine[]? before = null, ProjectCommandOrigin? origin = ProjectCommandOrigin.Detected) =>
        new(new ApprovalCard(5, 4, "run", ToolKind.Command, "check in 3 projects", Reason: null, string.Empty, ApprovalOfferKind.ForThread, OfferLabel: null, 0)
        {
            Workflow = "Build with review",
            Source = origin is ProjectCommandOrigin from ? new RunCommandSource("check", AgentOrigin.Project) { Origin = from } : null,
            Lines = asked,
            LinesAllowedBefore = before ?? [],
        },
            (_, _) => Task.CompletedTask, new TestKeyboard());

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return SeenCard.Show(view);
    }

    private static IEnumerable<Element> Tree(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    private static string[] Drawn(View view, string id) =>
        [.. Tree(view).OfType<View>().Where(part => part.IsVisible && DesignId.GetId(part)?.Split(' ')[0] == id).SelectMany(part => part is Label own ? [own] : Tree(part).OfType<Label>()).Select(label => label.Text)];

    private static string Text(ApprovalCardRow row) => string.Concat(row.TextAt(700).Parts.Select(part => part.Before + part.Text));

    [Fact]
    public void Each_line_stands_under_its_folder_and_its_kind_in_their_order_and_no_command_of_the_whole()
    {
        ApprovalCardRow row = Row([Top, Web, Odd], origin: null);

        View view = Bound(row);

        Drawn(view, TranscriptRowTemplate.CheckFolderId).ShouldBe(["Top folder", "web/", "a\\u{202E}b/"]);
        Drawn(view, TranscriptRowTemplate.CheckKindId).ShouldBe([".NET", "Node", "Node"]);
        Drawn(view, TranscriptRowTemplate.CheckCommandId).ShouldBe(["dotnet test", "npm test", "echo 1\necho 2"]);
        Text(row).ShouldNotContain("check in 3 projects");
        Text(row).IndexOf("web/", StringComparison.Ordinal).ShouldBeLessThan(Text(row).IndexOf("npm test", StringComparison.Ordinal));
    }

    [Fact]
    public void Its_title_says_how_many_commands_it_asks_about()
    {
        Row([Top, Web], [Odd]).Title.ShouldBe("Build with review wants to run 2 commands");
        Row([Web], [Odd]).Title.ShouldBe("Build with review wants to run a command");
    }

    [Fact]
    public void A_source_all_of_them_share_is_said_once_and_others_by_each_line()
    {
        Drawn(Bound(Row([Top, Web])), TranscriptRowTemplate.CheckLineSourceId).ShouldBeEmpty();
        Drawn(Bound(Row([Top, Web])), TranscriptRowTemplate.CardSourceId).ShouldBe(["check \u00B7 Detected by Saffron"]);

        View view = Bound(Row([Top, Odd]));

        Drawn(view, TranscriptRowTemplate.CheckLineSourceId).ShouldBe(["Detected by Saffron", "Yours, from Settings"]);
        Drawn(view, TranscriptRowTemplate.CardSourceId).ShouldBeEmpty();
    }

    [Fact]
    public void What_was_allowed_before_is_counted_and_shown_when_it_is_opened()
    {
        ApprovalCardRow row = Row([Web], [Top, Odd]);
        View view = Bound(row);

        Drawn(view, TranscriptRowTemplate.AllowedLinesId).ShouldBe(["2 more run with it, which you allowed for this thread before."]);
        Drawn(view, TranscriptRowTemplate.CheckCommandId).ShouldBe(["npm test"]);
        Text(row).ShouldNotContain("dotnet test");
        ContentButton toggle = Tree(view).OfType<ContentButton>().Single(button => DesignId.GetId(button) == TranscriptRowTemplate.AllowedLinesToggleId);
        SemanticProperties.GetDescription(toggle).ShouldBe("Show what you allowed before");

        toggle.Command!.Execute(null);

        Drawn(view, TranscriptRowTemplate.CheckCommandId).ShouldBe(["npm test", "dotnet test", "echo 1\necho 2"]);
        Drawn(view, TranscriptRowTemplate.CheckFolderId).ShouldBe(["web/", "Top folder", "a\\u{202E}b/"]);
        Text(row).ShouldContain("dotnet test");
        SemanticProperties.GetDescription(toggle).ShouldBe("Hide what you allowed before");

        toggle.Command!.Execute(null);

        Drawn(view, TranscriptRowTemplate.CheckCommandId).ShouldBe(["npm test"]);
    }

    [Fact]
    public void With_nothing_allowed_before_nothing_says_so()
    {
        View view = Bound(Row([Top, Web]));

        Drawn(view, TranscriptRowTemplate.AllowedLinesId).ShouldBeEmpty();
        Tree(view).OfType<ContentButton>().ShouldNotContain(button => button.IsVisible && DesignId.GetId(button) == TranscriptRowTemplate.AllowedLinesToggleId);
    }

    [Fact]
    public void The_length_counts_every_line_that_is_asked_about()
    {
        // The folders and lines: "dotnet test", "web/" and "npm test".
        Row([Top, Web]).LengthOfText.ShouldBe("The list is 2 commands, 23 characters on 2 lines. Read all of it before you allow it.");
        Row([Odd]).LengthOfText.ShouldStartWith("The list is 1 command, ");
    }

    [Fact]
    public void Another_line_or_folder_makes_another_card_to_look_at()
    {
        string of = ApprovalCardRow.ContentOf(Row([Top, Web]).Card);

        ApprovalCardRow.ContentOf(Row([Top, Web with { Folder = "wab/" }]).Card).ShouldNotBe(of);
        ApprovalCardRow.ContentOf(Row([Top, Web with { Line = "npm t" }]).Card).ShouldNotBe(of);
        ApprovalCardRow.ContentOf(Row([Top], [Web]).Card).ShouldNotBe(of);
        ApprovalCardRow.ContentOf(Row([Top, Web]).Card).ShouldBe(of);
    }

    [Fact]
    public void A_view_that_was_another_cards_shows_none_of_its_lines()
    {
        View view = Bound(Row([Top, Web], [Odd]));

        view.BindingContext = new ApprovalCardRow(new ApprovalCard(6, 5, "Bash", ToolKind.Command, "npm ci", null, string.Empty, ApprovalOfferKind.Exact, null, 0), (_, _) => Task.CompletedTask, new TestKeyboard());

        Drawn(view, TranscriptRowTemplate.CheckCommandId).ShouldBeEmpty();
        Drawn(view, TranscriptRowTemplate.AllowedLinesId).ShouldBeEmpty();
        Tree(view).OfType<Label>().ShouldContain(label => label.Text == "npm ci");
    }

    [Fact]
    public void An_opened_list_stays_open_when_the_same_request_gets_another_row()
    {
        ApprovalCardRow row = Row([Web], [Top]);
        row.ToggleAllowedBeforeCommand.Execute(null);
        ApprovalCardRow next = new(row.Card with { MoreWaiting = 1 }, (_, _) => Task.CompletedTask, new TestKeyboard());

        next.KeepGuardOf(row);

        next.ShowsAllowedBefore.ShouldBeTrue();
    }
}
