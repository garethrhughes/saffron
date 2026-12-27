using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0024, AC-3 (DQ-232, PLACEHOLDER words): the card for a command that asks for the network leads with that, in
/// Saffron's own label, and shows the agent's reason in another (infosec M-1), says once what the network reaches, and offers "Allow with network", "Run without network" and "Deny" in
/// that order, with no rule to keep and nothing focused by itself.
/// </summary>
public sealed class NetworkCardTests
{
    private const string Sentence = "With the network it can reach the internet, your local network and services on this computer, which may let it act as you. The folders the sandbox hides stay hidden.";

    private static ApprovalCardRow Row(string? reason = "Install the packages", List<ApprovalAnswer>? answers = null, string command = "npm ci") =>
        new(new ApprovalCard(5, 4, "Bash", ToolKind.Command, command, reason, Sentence, ApprovalOfferKind.Network, OfferLabel: null, 0),
            (_, answer) =>
            {
                answers?.Add(answer);
                return Task.CompletedTask;
            },
            new TestKeyboard());

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return row is ApprovalCardRow ? SeenCard.Show(view) : view;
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

    /// <summary>Infosec M-2 over feature 0047's round A: how long a command is changes none of its buttons.</summary>
    [Fact]
    public void A_long_command_has_the_same_buttons_and_no_other()
    {
        ApprovalCardRow row = Row(command: string.Join('\n', Enumerable.Repeat("npm ci --workspace packages/one", 60)));
        View view = Bound(row);

        VisibleButtons(view).ShouldBe(row.ButtonLabels);
        row.ButtonLabels.ShouldBe(["Allow with network", "Run without network", "Deny"]);

        // A view that was a connection's before.
        View again = Bound(new ApprovalCardRow(
            new ApprovalCard(6, 5, "mail__send", ToolKind.Connection, "{}", null, string.Empty, ApprovalOfferKind.None, OfferLabel: null, 0) { Connection = new ConnectionAsk("mail", "send", OffersThread: false, OffersAccept: false) { AfterCutOff = true } },
            (_, _) => Task.CompletedTask, new TestKeyboard()));
        again.BindingContext = row;
        VisibleButtons(again).ShouldBe(row.ButtonLabels);
    }

    /// <summary>The same of a command that asks for nothing more: Allow once is filled, as for a short one.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    public void A_long_ordinary_command_has_the_buttons_and_fills_of_a_short_one(int lines)
    {
        ApprovalCardRow row = new(
            new ApprovalCard(6, 5, "Bash", ToolKind.Command, string.Join('\n', Enumerable.Repeat("npm ci", lines)), null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0),
            (_, _) => Task.CompletedTask, new TestKeyboard());
        View view = Bound(row);

        VisibleButtons(view).ShouldBe(["Allow once", "Always allow this exact command", "Deny"]);
        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().Where(button => button.IsVisible).Select(button => button.Variant)
            .ShouldBe([ButtonVariant.Primary, ButtonVariant.Raised, ButtonVariant.Raised]);
    }

    [Fact]
    public void The_card_offers_no_rule_to_keep()
    {
        Row().OffersAlwaysAllow.ShouldBeFalse();
    }

    [Fact]
    public void Saffrons_ask_and_the_agents_words_are_apart()
    {
        // Infosec round 1, M-1 (DQ-232, PLACEHOLDER): the agent's words can never read as Saffron's own sentence.
        ApprovalCardRow row = Row();

        (row.Lead, row.Body).ShouldBe(("This command asks for the network.", "The agent says: Install the packages"));
    }

    [Fact]
    public void With_no_reason_only_the_ask_is_shown()
    {
        ApprovalCardRow row = Row(reason: null);

        (row.Lead, row.HasLead, row.HasBody).ShouldBe(("This command asks for the network.", true, false));
    }

    [Fact]
    public void The_ask_and_the_agents_words_are_drawn_in_two_labels()
    {
        IEnumerable<Label> labels = Tree(Bound(Row())).OfType<Label>().Where(label => label.IsVisible);

        (labels.Count(label => label.Text == "This command asks for the network."), labels.Count(label => label.Text == "The agent says: Install the packages"))
            .ShouldBe((1, 1));
    }

    [Fact]
    public void Saffrons_ask_comes_first_in_its_own_label_then_the_agents_words()
    {
        // The look (Saffron's heading weight against the agent's body text) is held by the NetworkApproval fidelity guard.
        List<string?> order = [.. Tree(Bound(Row())).OfType<Label>().Select(DesignId.GetId).Where(id => id is TranscriptRowTemplate.CardLeadId or TranscriptRowTemplate.CardReasonId)];

        order.ShouldBe([TranscriptRowTemplate.CardLeadId, TranscriptRowTemplate.CardReasonId]);
    }

    [Fact]
    public void An_ordinary_card_has_no_lead_and_its_body_is_the_reason()
    {
        ApprovalCardRow row = new(
            new ApprovalCard(5, 4, "Bash", ToolKind.Command, "ls", "List it", "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0),
            (_, _) => Task.CompletedTask, new TestKeyboard());

        (row.HasLead, row.Body).ShouldBe((false, "List it"));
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
            (_, _) => Task.CompletedTask, new TestKeyboard());

        VisibleButtons(Bound(row)).ShouldBe(["Allow once", "Always allow this exact command", "Deny"]);
    }
}
