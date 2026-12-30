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
/// Feature 0024, AC-3 (DQ-232): the card for a command that asks for the network leads with that, in
/// Saffron's own label, and shows the agent's reason in another (infosec M-1), lists what the network reaches, and offers "Run without network", "Allow with network" and "Deny" in
/// that order, with no rule to keep and nothing focused by itself.
/// </summary>
public sealed class NetworkCardTests
{
    private static readonly string[] Reaches =
        ["the internet", "your local network", "services on this computer, which may let it act as you"];

    private static ApprovalCardRow Row(string? reason = "Install the packages", List<ApprovalAnswer>? answers = null, string command = "npm ci", bool abstractSockets = false, string? startFolder = null, string rule = "") =>
        new(new ApprovalCard(5, 4, "Bash", ToolKind.Command, command, reason, rule, ApprovalOfferKind.Network, OfferLabel: null, 0) { ReachesAbstractSockets = abstractSockets, StartFolder = startFolder },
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
        Row().ButtonLabels.ShouldBe(["Run without network", "Allow with network", "Deny"]);
    }

    /// <summary>The coordinator's ask for feature 0048, part 3: what the list draws is the row's own named texts, so a copy can take them from there.</summary>
    [Fact]
    public void What_the_network_reaches_is_drawn_from_the_rows_own_texts()
    {
        ApprovalCardRow row = Row();

        string[] drawn = [.. Tree(Bound(row)).OfType<VerticalStackLayout>().Single(part => Design.DesignId.GetId(part) == TranscriptRowTemplate.ReachId)
            .GetVisualTreeDescendants().OfType<Label>().Select(label => label.Text)];

        drawn.ShouldBe([row.ReachesLead, .. row.Reaches, row.ReachesEnd]);
        drawn.ShouldAllBe(text => text.Length > 0);
    }

    [Fact]
    public void The_card_draws_the_three_choices_in_order_and_no_other()
    {
        VisibleButtons(Bound(Row())).ShouldBe(["Run without network", "Allow with network", "Deny"]);
    }

    /// <summary>Infosec M-2 over feature 0047's round A: how long a command is changes none of its buttons.</summary>
    [Fact]
    public void A_long_command_has_the_same_buttons_and_no_other()
    {
        ApprovalCardRow row = Row(command: string.Join('\n', Enumerable.Repeat("npm ci --workspace packages/one", 60)));
        View view = Bound(row);

        VisibleButtons(view).ShouldBe(row.ButtonLabels);
        row.ButtonLabels.ShouldBe(["Run without network", "Allow with network", "Deny"]);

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
        // Infosec round 1, M-1 (DQ-232): the agent's words can never read as Saffron's own sentence.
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

        (labels.Count(label => label.Text == "This command asks for the network."), labels.Count(label => Said(label) == "The agent says: Install the packages"))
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

    private static string? Said(Label label) => label.FormattedText is { } words ? string.Concat(words.Spans.Select(span => span.Text)) : label.Text;

    private static IEnumerable<string?> Drawn(View view, string id) => Tree(view).OfType<Label>().Where(label => DesignId.GetId(label) == id).Select(label => label.Text);

    /// <summary>D-S18: none is filled, and Deny is a ghost here.</summary>
    [Fact]
    public void No_choice_is_filled_and_deny_is_a_ghost()
    {
        Tree(Bound(Row())).OfType<ContentButton>().Where(button => button.IsVisible).Select(button => button.Variant)
            .ShouldBe([ButtonVariant.Raised, ButtonVariant.Raised, ButtonVariant.CardGhost]);
    }

    /// <summary>D-1, D-S22: a line for each thing, and the last only where Core says so, whatever its sentence says.</summary>
    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "It can also reach abstract sockets.")]
    [InlineData(true, "")]
    public void What_the_network_reaches_is_a_list(bool abstractSockets, string rule)
    {
        View view = Bound(Row(abstractSockets: abstractSockets, rule: rule));

        Drawn(view, TranscriptRowTemplate.ReachPointId).ShouldBe(
            abstractSockets ? [.. Reaches, "abstract sockets on this computer, such as the display's, which may let it act as you"] : Reaches);
        Drawn(view, TranscriptRowTemplate.HiddenFoldersId).ShouldBe(["The folders the sandbox hides stay hidden."]);
        Tree(view).OfType<Label>().ShouldContain(label => label.Text == "With the network it can reach:");
    }

    /// <summary>A view that was a network card's before says nothing of it on another's.</summary>
    [Fact]
    public void An_ordinary_card_in_the_same_view_has_none_of_it()
    {
        View view = Bound(Row());

        view.BindingContext = new ApprovalCardRow(
            new ApprovalCard(6, 5, "Bash", ToolKind.Command, "ls", "List it", "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0),
            (_, _) => Task.CompletedTask, new TestKeyboard());

        VisibleButtons(view).ShouldBe(["Allow once", "Always allow this exact command", "Deny"]);
        ((View)Tree(view).OfType<VisualElement>().Single(element => DesignId.GetId(element) == TranscriptRowTemplate.ReachId).Parent).IsVisible.ShouldBeFalse();
        Tree(view).OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.CardReasonId).Text.ShouldBe("List it");
    }

    /// <summary>DQ-513: where it starts, then the note on the last commit's file: one quiet line right under the command, and nowhere else on the card.</summary>
    [Fact]
    public void Where_it_starts_and_the_note_on_the_last_commit_are_one_line_under_the_command()
    {
        const string Note = "This line is not in the last commit's commands.yml.";
        ApprovalCardRow row = Row(startFolder: "src/web", rule: Note);
        View view = Bound(row);

        WrapRow line = Tree(view).OfType<WrapRow>().Single(part => DesignId.GetId(part) == TranscriptRowTemplate.CardUnderCommandId);
        Label[] labels = [.. line.Children.OfType<Label>()];
        labels.Select(label => (Said(label), label.IsVisible)).ShouldBe([("In src/web/", true), (Note, true)]);
        labels[0].FormattedText!.Spans.Select(span => (span.Text, span.FontFamily == Fonts.GeistMono400)).ShouldBe([("In ", false), ("src/web/", true)]);
        line.Spacing.ShouldBe(14);
        ((Layout)line.Parent).IndexOf(line).ShouldBeLessThan(((Layout)line.Parent).IndexOf(Tree(view).OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.CardLeadId)));
        Tree(view).OfType<Label>().Count(label => label.Text == Note).ShouldBe(1);
        row.RuleSentence.ShouldBeEmpty();

        // It is read, selected and copied where it stands.
        Saffron.UI.Selecting.CardTexts.Of(row).Parts.Select(part => part.Text).Take(5).ShouldBe(["The agent wants to run a command", "npm ci", "In src/web/", Note, "This command asks for the network."]);
    }

    [Theory]
    [InlineData(null, "", false)]
    [InlineData("src/web", "", true)]
    [InlineData(null, "This project has no commit to check this line against.", true)]
    public void The_line_under_the_command_is_there_only_with_something_to_say(string? startFolder, string rule, bool shown) =>
        Tree(Bound(Row(startFolder: startFolder, rule: rule))).OfType<WrapRow>().Single(part => DesignId.GetId(part) == TranscriptRowTemplate.CardUnderCommandId).IsVisible.ShouldBe(shown);

    /// <summary>Another card keeps its sentence, and its rule with the shield.</summary>
    [Fact]
    public void An_ordinary_card_keeps_its_own_lines()
    {
        ApprovalCardRow row = new(
            new ApprovalCard(5, 4, "Bash", ToolKind.Command, "ls", null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0) { StartFolder = "src/web" },
            (_, _) => Task.CompletedTask, new TestKeyboard());

        (row.StartFolderLine, row.CommitNote, row.RuleSentence).ShouldBe(("Starts in src/web", "", "Every command asks first in this thread."));
        Tree(Bound(row)).OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.CardStartFolderId).Text.ShouldBe("Starts in src/web");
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
