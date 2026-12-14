using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0024, AC-3 (DQ-232, PLACEHOLDER words): the card for a command that asks for the network leads with that and the
/// agent's reason, says once what the network reaches, and offers "Allow with network", "Run without network" and "Deny" in
/// that order, with no rule to keep and nothing focused by itself.
/// </summary>
public sealed class NetworkCardTests
{
    private const string Sentence = "With the network it can reach the internet, your local network and services on this computer. The folders the sandbox hides stay hidden.";

    private static ApprovalCardRow Row(string? reason = "Install the packages", List<ApprovalAnswer>? answers = null) =>
        new(new ApprovalCard(5, 4, "Bash", ToolKind.Command, "npm ci", reason, Sentence, ApprovalOfferKind.Network, OfferLabel: null, 0),
            (_, answer) =>
            {
                answers?.Add(answer);
                return Task.CompletedTask;
            });

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static IEnumerable<Element> Tree(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    private static IEnumerable<string?> VisibleButtons(View view) =>
        Tree(view).OfType<ContentButton>().Where(button => button.IsVisible).Select(SemanticProperties.GetDescription);

    [Fact]
    public void The_card_offers_the_three_choices_in_order()
    {
        Row().ButtonLabels.ShouldBe(["Allow with network", "Run without network", "Deny"]);
    }

    [Fact]
    public void The_card_draws_the_three_choices_in_order_and_no_other()
    {
        VisibleButtons(Bound(Row())).ShouldBe(["Allow with network", "Run without network", "Deny"]);
    }

    [Fact]
    public void The_card_offers_no_rule_to_keep()
    {
        Row().OffersAlwaysAllow.ShouldBeFalse();
    }

    [Fact]
    public void The_body_leads_with_the_ask_and_the_agents_reason()
    {
        Row().Body.ShouldBe("This command asks for the network. Install the packages");
    }

    [Fact]
    public void With_no_reason_the_body_is_the_ask_alone()
    {
        Row(reason: null).Body.ShouldBe("This command asks for the network.");
    }

    [Fact]
    public void The_rule_line_says_what_the_network_reaches_once()
    {
        Tree(Bound(Row())).OfType<Label>().Count(label => label.Text == Sentence).ShouldBe(1);
    }

    [Fact]
    public async Task Allow_with_network_answers_with_the_network()
    {
        List<ApprovalAnswer> answers = [];
        ApprovalCardRow row = Row(answers: answers);

        await row.AllowWithNetworkCommand.ExecuteAsync(null);

        answers.ShouldBe([ApprovalAnswer.AllowWithNetwork]);
    }

    [Fact]
    public async Task Run_without_network_answers_allow_once()
    {
        List<ApprovalAnswer> answers = [];
        ApprovalCardRow row = Row(answers: answers);

        await row.AllowOnceCommand.ExecuteAsync(null);

        answers.ShouldBe([ApprovalAnswer.AllowOnce]);
    }

    [Fact]
    public async Task Once_answered_every_button_is_disabled_and_the_pressed_one_spins()
    {
        ApprovalCardRow row = Row();
        View view = Bound(row);

        await row.AllowWithNetworkCommand.ExecuteAsync(null);

        Tree(view).OfType<ContentButton>().ShouldAllBe(button => !button.IsEnabled);
        ContentButton pressed = Tree(view).OfType<ContentButton>().Single(button => SemanticProperties.GetDescription(button) == "Allow with network");
        Tree(pressed).OfType<ActivityIndicator>().Single().IsVisible.ShouldBeTrue();
    }

    [Fact]
    public void Nothing_on_the_card_asks_for_focus()
    {
        Tree(Bound(Row())).OfType<VisualElement>().ShouldAllBe(element => !element.IsFocused);
    }

    [Fact]
    public void An_ordinary_card_never_draws_the_network_choices()
    {
        ApprovalCardRow row = new(
            new ApprovalCard(5, 4, "Bash", ToolKind.Command, "ls", null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0),
            (_, _) => Task.CompletedTask);

        VisibleButtons(Bound(row)).ShouldBe(["Allow once", "Always allow this exact command", "Deny"]);
    }
}
