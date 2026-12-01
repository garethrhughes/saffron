using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The approval card's view and the command row's two tail lines (feature 0003, sections 6.2 to 6.4), built as the
/// transcript builds them: the names assistive technology reads, the ids the geometry check reads, and what is drawn.
/// The accessibility tree and the keys are checked on Linux by scripts/fidelity/drive_slice2b.py.
/// </summary>
public sealed class ApprovalCardViewTests
{
    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static IEnumerable<Element> Tree(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    private static ApprovalCardRow CardRow(ApprovalOfferKind offer = ApprovalOfferKind.Prefix, string? label = "npm install", int more = 0) =>
        new(new ApprovalCard(5, 4, "Bash", ToolKind.Command, "npm install --save-dev msw", "It adds a dev dependency.", "Every command asks first in this thread.", offer, label, more),
            (_, _) => Task.CompletedTask);

    private static ContentButton Button(View view, string name) =>
        Tree(view).OfType<ContentButton>().Single(button => SemanticProperties.GetDescription(button) == name);

    [Fact]
    public void The_card_is_a_group_named_by_its_title_and_the_command_box_by_the_command()
    {
        View view = Bound(CardRow());

        Tree(view).OfType<Border>().ShouldContain(border => SemanticProperties.GetDescription(border) == "The agent wants to run a command");
        Tree(view).OfType<Border>().ShouldContain(border => SemanticProperties.GetDescription(border) == "Command: npm install --save-dev msw");
        Tree(view).OfType<SelectableLabel>().Single().Text.ShouldBe("npm install --save-dev msw");
    }

    [Fact]
    public void The_command_wraps_and_is_never_truncated()
    {
        Tree(Bound(CardRow())).OfType<SelectableLabel>().Single().LineBreakMode.ShouldBe(LineBreakMode.CharacterWrap);
    }

    [Fact]
    public void The_buttons_are_named_as_drawn_and_carry_the_ids_the_geometry_check_reads()
    {
        View view = Bound(CardRow());

        DesignId.GetId(Button(view, "Allow once")).ShouldBe("button:Allow once");
        DesignId.GetId(Button(view, "Always allow npm install in this thread")).ShouldBe("button:Always allow npm install in this thread");
        DesignId.GetId(Button(view, "Deny")).ShouldBe("button:Deny");
        DesignId.GetId(Tree(view).OfType<StatusMark>().Single()).ShouldBe("span:card-needs-you");
    }

    [Fact]
    public void Always_allows_words_are_a_mono_span_between_its_sentence()
    {
        Label label = Tree(Button(Bound(CardRow()), "Always allow npm install in this thread")).OfType<Label>().Single();

        label.FormattedText.Spans.Select(span => span.Text).ShouldBe(["Always allow ", "npm install", " in this thread"]);
        label.FormattedText.Spans[1].FontFamily.ShouldBe(Fonts.GeistMono400);
        label.FormattedText.Spans[1].FontSize.ShouldBe(12);
    }

    [Fact]
    public void With_no_offer_always_allow_is_hidden()
    {
        View view = Bound(CardRow(ApprovalOfferKind.None, null));

        Tree(view).OfType<ContentButton>().Where(button => button.IsVisible).Select(SemanticProperties.GetDescription).ShouldBe(["Allow once", "Deny"]);
    }

    [Fact]
    public async Task Once_answered_the_buttons_are_disabled()
    {
        ApprovalCardRow row = CardRow();
        View view = Bound(row);

        await row.AllowOnceCommand.ExecuteAsync(null);

        Tree(view).OfType<ContentButton>().ShouldAllBe(button => !button.IsEnabled);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void The_more_waiting_line_shows_only_when_requests_wait_behind(int more, bool shown)
    {
        View view = Bound(CardRow(more: more));

        Tree(view).OfType<Label>().Any(label => label.Text == "1 more waiting" && label.IsVisible).ShouldBe(shown);
    }

    [Fact]
    public void Nothing_on_the_card_asks_for_focus()
    {
        View view = Bound(CardRow());

        Tree(view).OfType<VisualElement>().ShouldAllBe(element => !element.IsFocused);
    }

    [Fact]
    public void A_command_row_draws_its_two_tail_lines()
    {
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Bash", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, "12 passing\n0 failing"), GroupPosition.Only));
        Label[] labels = [.. Tree(view).OfType<Label>().Where(label => label.IsVisible)];

        labels.Select(label => label.Text).ShouldBe(["Bash", "npm test", "done", "12 passing", "0 failing"]);
        view.HeightRequest.ShouldBe(11 + 20 + 3 + 1 + 17.25 + 17.25 + 4 + 11 + 14);
    }

    [Fact]
    public void A_waiting_row_says_waiting_for_you()
    {
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Bash", ToolKind.Command, "npm install --save-dev msw", ToolCallStatus.WaitingForYou, null), GroupPosition.Only));

        Tree(view).OfType<Label>().ShouldContain(label => label.Text == "waiting for you");
        SemanticProperties.GetDescription(view).ShouldBe("Bash npm install --save-dev msw, waiting for you");
    }
}
