using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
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
        return row is ApprovalCardRow ? SeenCard.Show(view) : view;
    }

    private static IEnumerable<Element> Tree(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    private static ApprovalCardRow CardRow(ApprovalOfferKind offer = ApprovalOfferKind.Exact, int more = 0, string? reason = "It adds a dev dependency.") =>
        new(new ApprovalCard(5, 4, "Bash", ToolKind.Command, "npm install --save-dev msw", reason, "Every command asks first in this thread.", offer, OfferLabel: null, more),
            (_, _) => Task.CompletedTask, new TestKeyboard());

    private static ContentButton Button(View view, string name) =>
        Tree(view).OfType<ContentButton>().Single(button => SemanticProperties.GetDescription(button) == name);

    [Fact]
    public void The_card_is_a_group_named_by_its_title_and_the_command_box_by_the_command()
    {
        View view = Bound(CardRow());

        Tree(view).OfType<Border>().ShouldContain(border => SemanticProperties.GetDescription(border) == "The agent wants to run a command");
        Tree(view).OfType<Border>().ShouldContain(border => SemanticProperties.GetDescription(border) == "Command: npm install --save-dev msw");
        Tree(view).OfType<SelectableLabel>().ShouldContain(text => text.IsVisible && text.Text == "npm install --save-dev msw");
    }

    [Fact]
    public void The_command_wraps_and_is_never_truncated()
    {
        Tree(Bound(CardRow())).OfType<SelectableLabel>().Single(text => text.IsVisible && text.Text == "npm install --save-dev msw").LineBreakMode.ShouldBe(LineBreakMode.CharacterWrap);
    }

    [Fact]
    public void The_buttons_are_named_as_drawn_and_carry_the_ids_the_geometry_check_reads()
    {
        View view = Bound(CardRow());

        DesignId.GetId(Button(view, "Allow once")).ShouldBe("button:Allow once");
        DesignId.GetId(Button(view, "Always allow this exact command")).ShouldBe("button:Always allow this exact command");
        DesignId.GetId(Button(view, "Deny")).ShouldBe("button:Deny");
        Tree(view).OfType<StatusMark>().Select(DesignId.GetId).ShouldContain("span:card-needs-you");
    }

    [Fact]
    public void The_rule_sits_on_its_own_line_with_a_twelve_pixel_shield()
    {
        View view = Bound(CardRow());

        Tree(view).OfType<Label>().Single(label => label.Text == "Every command asks first in this thread.").IsVisible.ShouldBeTrue();
        Tree(view).OfType<Label>().Single(label => label.Text == "It adds a dev dependency.").IsVisible.ShouldBeTrue();
        Microsoft.Maui.Controls.Shapes.Path shield = Tree(view).OfType<Microsoft.Maui.Controls.Shapes.Path>().Single(path => DesignId.GetId(path) == TranscriptRowTemplate.RuleShieldId);
        shield.WidthRequest.ShouldBe(12);
    }

    [Fact]
    public void A_run_steps_card_draws_where_its_command_came_from_on_its_own_line()
    {
        ApprovalCard card = CardRow().Card with { Workflow = "Build with review", Source = new RunCommandSource("check", AgentOrigin.Project) };
        View view = Bound(new ApprovalCardRow(card, (_, _) => Task.CompletedTask, new TestKeyboard()));

        Label source = Tree(view).OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.CardSourceId);
        (source.Text, source.IsVisible).ShouldBe(("check · From this project's .saffron/commands.yml", true));
    }

    [Fact]
    public void An_agents_card_draws_no_source_line()
    {
        View view = Bound(CardRow());

        Tree(view).OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.CardSourceId).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void With_no_reason_the_body_line_is_hidden()
    {
        View view = Bound(CardRow(reason: null));

        Tree(view).OfType<Label>().Where(label => label.IsVisible && !Tree(view).OfType<MarkedLine>().Any(line => !line.IsVisible && Tree(line).Contains(label))).Select(label => label.Text).ShouldNotContain(string.Empty);
    }

    [Fact]
    public void With_no_offer_always_allow_is_hidden()
    {
        View view = Bound(CardRow(ApprovalOfferKind.None));

        Tree(view).OfType<ContentButton>().Where(button => button.IsVisible).Select(SemanticProperties.GetDescription).ShouldBe(["Allow once", "Deny"]);
    }

    [Fact]
    public async Task Once_answered_the_buttons_are_disabled_and_only_the_pressed_one_spins()
    {
        ApprovalCardRow row = CardRow();
        View view = Bound(row);
        Tree(view).OfType<ActivityIndicator>().ShouldAllBe(spinner => !spinner.IsVisible);

        await row.DenyCommand.ExecuteAsync(null);

        Tree(view).OfType<ContentButton>().ShouldAllBe(button => !button.IsEnabled);
        ActivityIndicator spinning = Tree(view).OfType<ActivityIndicator>().Single(spinner => spinner.IsVisible);
        (spinning.IsRunning, spinning.WidthRequest, spinning.HeightRequest).ShouldBe((true, 12d, 12d));
        Tree(Button(view, "Deny")).OfType<ActivityIndicator>().Single().ShouldBeSameAs(spinning);
    }

    [Theory]
    [InlineData(0, "The agent is paused")]
    [InlineData(1, "1 more waiting")]
    public void More_waiting_takes_the_paused_texts_place(int more, string text)
    {
        View view = Bound(CardRow(more: more));

        Tree(view).OfType<Label>().Count(label => label.Text is "The agent is paused" or "1 more waiting").ShouldBe(1);
        Tree(view).OfType<Label>().Single(label => label.Text == text).IsVisible.ShouldBeTrue();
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
        Label[] labels = [.. Tree(view).OfType<Label>().Where(IsDrawn)];

        labels.Select(label => label.Text).ShouldBe(["Bash", "npm test", "done", "12 passing", "0 failing"]);
        view.HeightRequest.ShouldBe(11 + 20 + 3 + 1 + 17 + 17 + 4 + 11 + 14);
    }

    private static bool IsDrawn(Element label)
    {
        for (Element? at = label; at is VisualElement element; at = at.Parent)
        {
            if (!element.IsVisible)
            {
                return false;
            }
        }

        return true;
    }

    [Fact]
    public void A_waiting_row_says_waiting_for_you()
    {
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Bash", ToolKind.Command, "npm install --save-dev msw", ToolCallStatus.WaitingForYou, null), GroupPosition.Only));

        Tree(view).OfType<Label>().ShouldContain(label => label.Text == "waiting for you");
        SemanticProperties.GetDescription(view).ShouldBe("Bash npm install --save-dev msw, waiting for you");
    }
}
