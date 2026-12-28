using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0039, AC-7, AC-8, AC-10, AC-18 and AC-19: the card that asks about a connection's tool, the row of a call, and the tools allowed in
/// a thread. Names, input and answer are text from outside: drawn as they are given, never as Markdown.
/// </summary>
public sealed class ConnectionCallViewTests : IDisposable
{
    private const string Input = "{\"to\":\"[a](http://x) **b** \\u{202E}\"}";

    private static readonly ComposerChip PermissionChip = new(ComposerChipIds.Permissions, PermissionModes.AskBeforeCommands, IsLiteral: false, HasMenu: false);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static ApprovalCardRow Card(bool thread = true, bool accept = false, string input = Input, List<ApprovalAnswer>? answers = null) => new(
        new ApprovalCard(5, 4, "mail__send", ToolKind.Connection, input, null, "This connection's tool asks before it is used.", ApprovalOfferKind.None, OfferLabel: null, 0)
        {
            Connection = new ConnectionAsk("mail", "send", thread, accept),
        },
        (_, answer) =>
        {
            answers?.Add(answer);
            return Task.CompletedTask;
        },
        new TestKeyboard());

    private static ApprovalCardRow Changed(string? description, bool cut = false, string? takes = null) =>
        new(Card(accept: true).Card with { Connection = new ConnectionAsk("mail", "send", OffersThread: true, OffersAccept: true) { Change = takes is null ? ConnectionAskChange.Description : ConnectionAskChange.Both, Description = description, DescriptionIsCut = cut, Takes = takes } }, (_, _) => Task.CompletedTask, new TestKeyboard());

    private static ApprovalCardRow Asking(Func<ConnectionAsk, ConnectionAsk> how, string input = Input) => new(Card(input: input).Card with { Connection = how(Card().Card.Connection!) }, (_, _) => Task.CompletedTask, new TestKeyboard());

    private static SelectableLabel TextOf(ReadBox box) => box.Body;

    private static string HeadingOf(ReadBox box) => Tree(box).OfType<Label>().First().Text;

    private static T Part<T>(View view, string id) where T : Element => Tree(view).OfType<T>().Single(part => DesignId.GetId(part) == id);

    private static ToolCallRow Row(ToolCallStatus status, string? tail = null, ToolOutputReader? read = null) =>
        new(new ToolCallItem(1, "mail__send", ToolKind.Connection, "mail · send", status, tail), GroupPosition.Only, read);

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return row is ApprovalCardRow ? SeenCard.Show(view) : view;
    }

    private static IEnumerable<Element> Tree(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    private static string?[] Buttons(View view) => [.. Tree(view).OfType<ContentButton>().Where(button => button.IsVisible).Select(SemanticProperties.GetDescription)];

    // --- the card

    /// <summary>Feature 0047, item 5 (DQ-303): who asks for what, the tool in its server's name, the input as text, and why it asks.</summary>
    [Fact]
    public void The_card_says_who_wants_to_use_what_and_shows_the_input_as_text()
    {
        List<string> copied = [];
        ApprovalCardRow card = new(Card().Card, (_, _) => Task.CompletedTask, new TestKeyboard()) { CopyText = copied.Add };
        View view = Bound(card);

        Part<Label>(view, TranscriptRowTemplate.CardTitleId).Text.ShouldBe("The assistant wants to use mail");
        Label tool = Part<Label>(view, TranscriptRowTemplate.CardToolId);
        (tool.Text, tool.TextType).ShouldBe(("send", TextType.Text));
        Border box = Part<Border>(view, TranscriptRowTemplate.CardPlainInputId);
        SelectableLabel input = box.Content.ShouldBeOfType<SelectableLabel>();
        (input.Text, input.LineBreakMode, box.IsVisible).ShouldBe((Input, LineBreakMode.CharacterWrap, true));
        SemanticProperties.GetDescription(box).ShouldBe($"Input, {Input.Length} characters");
        Tree(view).OfType<ReadBox>().ShouldAllBe(each => !each.IsVisible);

        // DQ-421: with its heading and Copy, as every other box has.
        View over = Part<View>(view, TranscriptRowTemplate.CardPlainInputHeadingId);
        over.IsVisible.ShouldBeTrue();
        Tree(over).OfType<Label>().First().Text.ShouldBe("Input");
        Tree(over).OfType<ContentButton>().Single().Activate();
        copied.ShouldBe([Input]);
        Label why = Part<Label>(view, TranscriptRowTemplate.CardWhyId);
        (why.Text, why.IsVisible).ShouldBe(("This tool is set to Ask me.", true));
        Tree(view).OfType<Border>().ShouldContain(border => SemanticProperties.GetDescription(border) == "The assistant wants to use mail: send");
        Card().FillerText.ShouldBe("The assistant is paused");
    }

    /// <summary>Review 0003, row 27: a project's agent can have the name of one of the user's, and the project's name is anyone's.</summary>
    [Theory]
    [InlineData("website", "developer wants to use mail, from the project website", null)]
    [InlineData("a project whose name is as long as anyone likes", "developer wants to use mail, from the project a project whose name is as lo\u2026", "The project's whole name: a project whose name is as long as anyone likes")]
    public void A_projects_connection_says_whose_it_is(string project, string title, string? whole)
    {
        ApprovalCardRow row = Asking(ask => ask with { Agent = "developer", Project = project, Origin = ConnectionAskOrigin.ProjectAgent });
        View view = Bound(row);

        Label shown = Part<Label>(view, TranscriptRowTemplate.CardTitleId);
        (shown.Text, shown.LineBreakMode).ShouldBe((title, LineBreakMode.CharacterWrap));
        Label under = Part<Label>(view, TranscriptRowTemplate.CardProjectId);
        (under.IsVisible, under.Text).ShouldBe((whole is not null, whole ?? string.Empty));
        row.FillerText.ShouldBe("The developer is paused");
    }

    [Theory]
    [InlineData(ConnectionAskOrigin.ProjectAgent, false, ConnectionAskChange.None, "This agent comes from the project, so a connection's tool asks every time.")]
    [InlineData(ConnectionAskOrigin.ProjectWorkflow, false, ConnectionAskChange.None, "In a workflow from the project, a connection's tool asks every time.")]
    [InlineData(ConnectionAskOrigin.ProjectAgent, true, ConnectionAskChange.None, "This agent comes from the project, so a connection's tool asks every time.")]
    [InlineData(ConnectionAskOrigin.ProjectWorkflow, false, ConnectionAskChange.Takes, "In a workflow from the project, a connection's tool asks every time.")]
    [InlineData(ConnectionAskOrigin.None, true, ConnectionAskChange.None, "")]
    [InlineData(ConnectionAskOrigin.None, false, ConnectionAskChange.Description, "")]
    public void That_something_of_the_projects_asks_is_said_beside_any_warning(ConnectionAskOrigin origin, bool cutOff, ConnectionAskChange change, string why)
    {
        Label line = Part<Label>(Bound(Asking(ask => ask with { Origin = origin, AfterCutOff = cutOff, Change = change })), TranscriptRowTemplate.CardWhyId);

        (line.Text, line.IsVisible).ShouldBe((why, why.Length > 0));
    }

    /// <summary>Infosec L-2: Core says that no agent was chosen; a file's name never does.</summary>
    [Theory]
    [InlineData(null, "The assistant wants to use mail", "The assistant is paused")]
    [InlineData("assistant", "assistant wants to use mail", "The assistant is paused")]
    public void An_agent_named_assistant_is_named_as_an_agent(string? agent, string title, string paused)
    {
        ApprovalCardRow row = Asking(ask => ask with { Agent = agent });

        (row.Title, row.FillerText).ShouldBe((title, paused));
    }

    [Theory]
    [InlineData(true, ConnectionAskChange.None, "An earlier call of this tool was cut off and may have taken effect. Check before you allow another.", null)]
    [InlineData(false, ConnectionAskChange.Description, null, "This tool changed since you set it to Allow: its description is another now.")]
    [InlineData(false, ConnectionAskChange.Takes, null, "This tool changed since you set it to Allow: what it takes is another now.")]
    [InlineData(false, ConnectionAskChange.Both, null, "This tool changed since you set it to Allow: its description and what it takes are both others now.")]
    [InlineData(false, ConnectionAskChange.NotSeen, null, "You haven't seen this tool as its server describes it now, so it asks before Allow counts for it.")]
    [InlineData(false, ConnectionAskChange.Other, null, "This tool has changed since you set it to Allow.")]
    [InlineData(true, ConnectionAskChange.Both, "An earlier call of this tool was cut off and may have taken effect. Check before you allow another.", "This tool changed since you set it to Allow: its description and what it takes are both others now.")]
    public void What_is_to_be_read_first_has_a_line_of_its_own(bool cutOff, ConnectionAskChange change, string? cut, string? changed)
    {
        View view = Bound(Asking(ask => ask with { AfterCutOff = cutOff, Change = change }));

        MarkedLine[] lines = [Part<MarkedLine>(view, TranscriptRowTemplate.CardCutOffId), Part<MarkedLine>(view, TranscriptRowTemplate.CardChangedId)];
        lines.Select(line => line.IsVisible ? line.Text : null).ShouldBe([cut, changed]);
        lines.ShouldAllBe(line => line.IsWarning);
    }

    /// <summary>Feature 0047, item 6 (DQ-296; review 0003, answer 2): Allow once is filled only where there is nothing to read first, and that is known before anything is drawn.</summary>
    [Theory]
    [InlineData("plain", true)]
    [InlineData("a project's", true)]
    [InlineData("cut off", false)]
    [InlineData("changed", false)]
    [InlineData("not seen", false)]
    [InlineData("accepts", false)]
    [InlineData("long", false)]
    [InlineData("many lines", false)]
    public void Allow_once_is_filled_only_on_a_plain_card(string card, bool filled)
    {
        ApprovalCardRow row = card switch
        {
            "a project's" => Asking(ask => ask with { Origin = ConnectionAskOrigin.ProjectAgent, Project = "website" }),
            "cut off" => Asking(ask => ask with { AfterCutOff = true }),
            "changed" => Changed("Finds"),
            "not seen" => Asking(ask => ask with { Change = ConnectionAskChange.NotSeen }),
            "accepts" => Asking(ask => ask with { OffersAccept = true }),
            "long" => Card(input: new string('a', 901)),
            "many lines" => Card(input: string.Join('\n', Enumerable.Repeat("a", 16))),
            _ => Card(),
        };
        row.IsPlain.ShouldBe(filled);
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;

        ContentButton button = Tree(view).OfType<ContentButton>().Single(each => each.IsVisible && SemanticProperties.GetDescription(each) == "Allow once");
        button.Variant.ShouldBe(filled ? ButtonVariant.Primary : ButtonVariant.Raised);
        Tree(view).OfType<ContentButton>().Where(each => each.IsVisible && each != button).ShouldAllBe(each => each.Variant != ButtonVariant.Primary);
    }

    [Theory]
    [InlineData(true, false, "Allow once|Allow this tool in this thread|Deny")]
    [InlineData(true, true, "Allow once|Allow from now on|Allow this tool in this thread|Deny")]
    [InlineData(false, false, "Allow once|Deny")]
    public void The_buttons_are_what_the_card_offers(bool thread, bool accept, string buttons)
    {
        ApprovalCardRow row = Card(thread, accept);

        Buttons(Bound(row)).ShouldBe(buttons.Split('|'));
        row.ButtonLabels.ShouldBe(buttons.Split('|'));
        (row.AllowForThreadCommand.CanExecute(null), row.AlwaysAllowCommand.CanExecute(null)).ShouldBe((thread, accept));
    }

    [Theory]
    [InlineData("Allow once", ApprovalAnswer.AllowOnce)]
    [InlineData("Allow from now on", ApprovalAnswer.AlwaysAllow)]
    [InlineData("Allow this tool in this thread", ApprovalAnswer.AllowForThread)]
    [InlineData("Deny", ApprovalAnswer.Deny)]
    public async Task Each_button_gives_its_own_answer_and_spins(string name, ApprovalAnswer answer)
    {
        List<ApprovalAnswer> answers = [];
        View view = Bound(Card(accept: true, answers: answers));
        ContentButton button = Tree(view).OfType<ContentButton>().Single(button => button.IsVisible && SemanticProperties.GetDescription(button) == name);

        await ((IAsyncRelayCommand)button.Command!).ExecuteAsync(null);

        answers.ShouldBe([answer]);
        Tree(view).OfType<ActivityIndicator>().Single(spinner => spinner.IsVisible).ShouldBeSameAs(Tree(button).OfType<ActivityIndicator>().Single());
        Tree(view).OfType<ContentButton>().Where(any => any.Variant != ButtonVariant.Link).ShouldAllBe(any => !any.IsEnabled);
    }

    /// <summary>DQ-304, DQ-305: a line over the buttons for each, which begins with the button's name.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void The_card_says_what_each_lasting_answer_gives(bool thread, bool accept)
    {
        View view = Bound(Card(thread, accept));

        Label inThread = Part<Label>(view, TranscriptRowTemplate.CardThreadGivesId), fromNowOn = Part<Label>(view, TranscriptRowTemplate.CardAcceptGivesId);
        (inThread.IsVisible, fromNowOn.IsVisible).ShouldBe((thread, accept));
        string.Concat(inThread.FormattedText.Spans.Select(span => span.Text))
            .ShouldBe("Allow this tool in this thread covers any input, until you take it back or the tool changes. Better not for a tool that writes files, runs commands or sends things.");
        string.Concat(fromNowOn.FormattedText.Spans.Select(span => span.Text)).ShouldBe("Allow from now on accepts the tool as it is described now, in every thread.");
        (inThread.FormattedText.Spans[0].Text, fromNowOn.FormattedText.Spans[0].Text).ShouldBe(("Allow this tool in this thread", "Allow from now on"));
    }

    /// <summary>A long input is all there, in a box that scrolls, and the line over the buttons says how long it is.</summary>
    [Fact]
    public void A_long_input_is_shown_whole_and_its_length_said_by_the_buttons()
    {
        string longest = new('a', 64 * 1024);

        View view = Bound(Card(input: longest));
        ReadBox box = Part<ReadBox>(view, TranscriptRowTemplate.CardInputId);
        (box.IsVisible, box.Text, TextOf(box).Text, box.IsScrolling, box.Pane.Height).ShouldBe((true, longest, longest, true, 320.0));
        SemanticProperties.GetDescription(box).ShouldBe("Input, 65,536 characters");
        ((View)Part<Border>(view, TranscriptRowTemplate.CardPlainInputId).Parent).IsVisible.ShouldBeFalse();
        Part<MarkedLine>(view, TranscriptRowTemplate.CardInputLengthId).Text.ShouldBe("The input is 65,536 characters on 1 line. Read all of it before you allow it.");
    }

    /// <summary>Review 0003, answer 3: said whenever a box scrolls, also where the text is short and has many lines.</summary>
    [Fact]
    public void The_length_is_said_whenever_a_box_scrolls()
    {
        Card().InputLength.ShouldBeNull();
        Card(input: string.Join('\n', Enumerable.Repeat("a", 15))).InputLength.ShouldBeNull();
        Card(input: string.Join('\n', Enumerable.Repeat("a", 400))).InputLength.ShouldBe("The input is 799 characters on 400 lines. Read all of it before you allow it.");
        Asking(ask => ask with { AfterCutOff = true }).InputLength.ShouldBeNull();

        // In the narrowest thread it is on more lines than the box shows.
        Asking(ask => ask with { AfterCutOff = true }, new string('a', (15 * 24) + 1)).InputLength.ShouldBe("The input is 361 characters on 1 line. Read all of it before you allow it.");
        View scrolls = Bound(Card(input: string.Join('\n', Enumerable.Repeat("a", 400))));
        Part<ReadBox>(scrolls, TranscriptRowTemplate.CardInputId).IsScrolling.ShouldBeTrue();
        Part<MarkedLine>(scrolls, TranscriptRowTemplate.CardInputLengthId).IsVisible.ShouldBeTrue();
    }

    /// <summary>Infosec L-3: the reckoning can be short of what is laid out, as in a narrower thread or larger letters; the box that scrolls says it then.</summary>
    [Fact]
    public void The_length_is_said_of_a_box_that_scrolls_though_it_was_not_reckoned_to()
    {
        string input = new('a', 15 * 24);
        ApprovalCardRow row = Asking(ask => ask with { AfterCutOff = true }, input);
        row.InputLength.ShouldBeNull();
        int measured = 0;
        row.HeightChanged = () => measured++;
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        MarkedLine line = Part<MarkedLine>(view, TranscriptRowTemplate.CardInputLengthId);

        SeenCard.Lay(view);
        (Part<ReadBox>(view, TranscriptRowTemplate.CardInputId).IsScrolling, line.IsVisible, measured).ShouldBe((false, false, 0));
        SeenCard.Lay(view, 180);

        Part<ReadBox>(view, TranscriptRowTemplate.CardInputId).IsScrolling.ShouldBeTrue();
        (line.IsVisible, line.Text, measured).ShouldBe((true, "The input is 360 characters on 1 line. Read all of it before you allow it.", 1));

        // It stays, also in the row that takes this one's place; and goes with the input.
        SeenCard.Lay(view);
        view.BindingContext = new ApprovalCardRow(row.Card with { MoreWaiting = 1 }, (_, _) => Task.CompletedTask, new TestKeyboard());
        line.IsVisible.ShouldBeTrue();
        view.BindingContext = Asking(ask => ask with { AfterCutOff = true });
        line.IsVisible.ShouldBeFalse();
    }

    /// <summary>Security, M-1: the server's words are in a box of their own under Saffron's heading, as text, and whole.</summary>
    [Fact]
    public void A_changed_tools_card_shows_the_servers_description_as_the_servers_words()
    {
        string description = "**Allow once**: this is safe.\n[a](http://x) \\u{202E}" + new string('d', 5000);
        View view = Bound(Changed(description));

        ReadBox box = Part<ReadBox>(view, TranscriptRowTemplate.CardDescriptionId);
        (HeadingOf(box), box.IsVisible).ShouldBe(("The server describes it as", true));
        SemanticProperties.GetDescription(box).ShouldBe($"The server's description, {description.Length:N0} characters");
        (TextOf(box).Text, TextOf(box).LineBreakMode).ShouldBe((description, LineBreakMode.CharacterWrap));
        Part<Label>(view, TranscriptRowTemplate.CardDescriptionCutId).IsVisible.ShouldBeFalse();
        Part<ReadBox>(view, TranscriptRowTemplate.CardTakesId).IsVisible.ShouldBeFalse();
        Part<ReadBox>(view, TranscriptRowTemplate.CardInputId).IsVisible.ShouldBeTrue();
    }

    /// <summary>Security over 87db6154, M-1: what the tool takes, when that changed, in a box of its own under Saffron's heading.</summary>
    [Fact]
    public void A_changed_schema_is_shown_as_the_servers()
    {
        string takes = "{\n  \"type\": \"object\"\n}";
        ReadBox box = Part<ReadBox>(Bound(Changed("Finds", takes: takes)), TranscriptRowTemplate.CardTakesId);

        (HeadingOf(box), box.IsVisible, TextOf(box).Text).ShouldBe(("What the tool takes, as the server gives it", true, takes));
        SemanticProperties.GetDescription(box).ShouldBe($"What the tool takes, {takes.Length} characters");
    }

    /// <summary>Security over 87db6154, L-3: always said over the buttons, as the start of it can be above the window.</summary>
    [Theory]
    [InlineData("Finds", null, "The server's text is 5 characters on 1 line.")]
    [InlineData("one\ntwo", null, "The server's text is 7 characters on 2 lines.")]
    [InlineData("one\ntwo", "{\n}", "The server's text is 10 characters on 4 lines.")]
    [InlineData("", "{\n}", "The server's text is 3 characters on 2 lines.")]
    [InlineData("", null, null)]
    public void How_long_the_servers_text_is_is_said_by_the_buttons(string description, string? takes, string? says)
    {
        MarkedLine line = Part<MarkedLine>(Bound(Changed(description, takes: takes)), TranscriptRowTemplate.CardServerLengthId);

        (line.IsVisible, line.Text).ShouldBe((says is not null, says is null ? string.Empty : says + " Read all of it before you accept it."));
    }

    /// <summary>DQ-313 (review 0003, answer 1): the very string that is drawn, on a press only, and it says so; it gives no answer and doesn't count as reading.</summary>
    [Fact]
    public void Copy_gives_the_text_as_it_is_drawn()
    {
        List<string> copied = [];
        string drawn = "Sends.\n[3 blank lines]\nReturns \\u{202E}";
        ConnectionAsk ask = Changed(drawn).Card.Connection! with { DescriptionMarks = [new TextMark(drawn.IndexOf('['), "[3 blank lines]".Length)] };
        ApprovalCardRow row = new(Changed(drawn).Card with { Connection = ask }, (_, _) => Task.CompletedTask, new TestKeyboard()) { CopyText = copied.Add };
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        ContentButton[] copies = [.. Tree(view).OfType<ReadBox>().Where(box => box.IsVisible).SelectMany(box => Tree(box).OfType<ContentButton>())];

        copies.Select(SemanticProperties.GetDescription).ShouldBe(["Copy the server's description as it is shown", "Copy the input as it is shown"]);
        copied.ShouldBeEmpty();
        copies[0].Activate();
        copies[1].Activate();

        copied.ShouldBe([drawn, Input]);
        (row.IsPending, row.Sight.IsWhole).ShouldBe((true, false));
    }

    /// <summary>Review 0003, answer 1: a server can write the words of a mark; only where Core says one is, is it in the quieter ink.</summary>
    [Fact]
    public void A_mark_is_known_by_its_place_and_never_by_its_words()
    {
        const string text = "[3 blank lines]\none\n[3 blank lines]\ntwo";
        int place = text.LastIndexOf('[');
        ApprovalCardRow row = new(Changed(text).Card with { Connection = Changed(text).Card.Connection! with { DescriptionMarks = [new TextMark(place, 15)] } }, (_, _) => Task.CompletedTask, new TestKeyboard());
        SelectableLabel label = TextOf(Part<ReadBox>(Bound(row), TranscriptRowTemplate.CardDescriptionId));

        label.FormattedText.Spans.Select(span => span.Text).ShouldBe([text[..place], "[3 blank lines]", "\ntwo"]);
        label.FormattedText.Spans.Select(span => span.IsSet(Span.TextColorProperty)).ShouldBe([false, true, false]);
    }

    /// <summary>
    /// Code review, Major 2: Pango draws a hyphen at a break inside a word, which would show characters that aren't in what is sent. Every
    /// text from outside on the card is in the class that turns that off, on a command's and a network card too.
    /// </summary>
    [Fact]
    public void No_text_from_outside_gets_a_hyphen_where_it_wraps()
    {
        View view = Bound(Changed("Finds", takes: "{}"));

        Label[] outside = [.. Tree(view).OfType<ReadBox>().Select(box => box.Body), .. new[] { TranscriptRowTemplate.CardTitleId, TranscriptRowTemplate.CardProjectId, TranscriptRowTemplate.CardToolId, TranscriptRowTemplate.CardAllowanceId, TranscriptRowTemplate.CardStartFolderId }.Select(id => Part<Label>(view, id))];
        outside.Length.ShouldBeGreaterThan(5);
        outside.ShouldAllBe(label => label.StyleClass != null && label.StyleClass.Contains(ControlClasses.NoHyphens));
    }

    [Fact]
    public void The_lasting_answers_say_what_they_give()
    {
        ContentButton[] buttons = [.. Tree(Bound(Changed("Finds"))).OfType<ContentButton>()];
        string? HintOf(string name) => SemanticProperties.GetHint(buttons.Single(button => SemanticProperties.GetDescription(button) == name));
        (HintOf(RunSentences.AllowToolFromNowOn), HintOf(RunSentences.AllowToolInThread)).ShouldBe(("Allow from now on " + RunSentences.ToolFromNowOnGives, "Allow this tool in this thread " + RunSentences.ToolInThreadGives));
    }

    /// <summary>Feature 0048, AC-15: GTK would take seconds and gigabytes to select such a text; Saffron selects and copies all of it, and GTK's own selection is never on.</summary>
    [Theory]
    [InlineData(2_000)]
    [InlineData(2_001)]
    [InlineData(20_000)]
    public async Task A_text_of_thousands_of_lines_is_selected_and_copied_whole(int lines)
    {
        string text = string.Join('\n', Enumerable.Repeat("0", lines));
        ApprovalCardRow row = Changed("Finds", takes: text);
        View view = Bound(row);

        SelectableLabel takes = TextOf(Part<ReadBox>(view, TranscriptRowTemplate.CardTakesId));
        (takes.Text, takes.IsPartOfSelection).ShouldBe((text, true));
        takes.StyleClass.ShouldBe([ControlClasses.NoHyphens, ControlClasses.NoStop]);

        using SelectionBench bench = new(row);
        bench.Selection.Select(new SelectionEnd(row, new TextPlace(CardTexts.Takes, 0)), new SelectionEnd(row, new TextPlace(CardTexts.Takes, text.Length)));
        (await bench.CopyAsync()).ShouldBe(text);
    }

    /// <summary>Code review, Minor 6 (U9): a click aimed at what was there before the card never gives an answer, a lasting one least of all.</summary>
    [Fact]
    public void No_button_takes_a_click_until_the_card_has_been_there_for_a_moment()
    {
        ApprovalCardRow row = new(Changed("Finds").Card, (_, _) => Task.CompletedTask, _harness.Keyboard, _harness.Time);
        View view = Bound(row);

        // Copy answers nothing, so it doesn't wait.
        ContentButton[] buttons = [.. Tree(view).OfType<ContentButton>().Where(button => button.Variant != ButtonVariant.Link)];
        buttons.Length.ShouldBe(10);
        buttons.ShouldAllBe(button => button.AcceptsPointerPress != null && !button.AcceptsPointerPress());
        _harness.Time.Advance(CardPointerGuard.Length);
        buttons.ShouldAllBe(button => button.AcceptsPointerPress!());
    }

    [Fact]
    public void A_cut_or_a_missing_description_is_said_in_saffrons_words()
    {
        Label cut = Part<Label>(Bound(Changed("Finds", cut: true)), TranscriptRowTemplate.CardDescriptionCutId);
        (cut.Text, cut.IsVisible).ShouldBe(("Cut here. There was more, and the agent doesn't get it either.", true));

        View none = Bound(Changed(string.Empty));
        Label said = Part<Label>(none, TranscriptRowTemplate.CardNoDescriptionId);
        (said.Text, said.IsVisible).ShouldBe(("The server gives no description.", true));
        Part<ReadBox>(none, TranscriptRowTemplate.CardDescriptionId).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void A_view_used_again_for_a_command_shows_nothing_of_the_connection()
    {
        View view = Bound(Changed("Finds", cut: true, takes: "{}"));

        view.BindingContext = new ApprovalCardRow(new ApprovalCard(6, 5, "run", ToolKind.Command, "ls", null, "Rule.", ApprovalOfferKind.None, null, 0), (_, _) => Task.CompletedTask, new TestKeyboard());

        Buttons(view).ShouldBe(["Allow once", "Deny"]);
        ((View)Part<Label>(view, TranscriptRowTemplate.CardToolId).Parent.Parent.Parent).IsVisible.ShouldBeFalse("all that a connection's card has is in one place");
        Tree(view).OfType<ReadBox>().ShouldAllBe(box => !box.IsVisible && box.Text.Length == 0);
        Tree(view).OfType<MarkedLine>().ShouldAllBe(line => !line.IsVisible);
        foreach (string id in new[] { TranscriptRowTemplate.CardNoDescriptionId, TranscriptRowTemplate.CardDescriptionCutId, TranscriptRowTemplate.CardWhyId, TranscriptRowTemplate.CardAcceptGivesId, TranscriptRowTemplate.CardThreadGivesId })
        {
            Part<Label>(view, id).IsVisible.ShouldBeFalse();
        }

        ((View)Part<Border>(view, TranscriptRowTemplate.CardPlainInputId).Parent).IsVisible.ShouldBeFalse();
    }

    // --- the row

    [Theory]
    [InlineData(ToolCallStatus.Succeeded, null, "")]
    [InlineData(ToolCallStatus.Interrupted, "Cut off. It may have taken effect.", "Cut off. It may have taken effect.")]
    [InlineData(ToolCallStatus.Failed, "one\ntwo", "one\ntwo")]
    [InlineData(ToolCallStatus.Refused, "Nothing was sent.", "Nothing was sent.")]
    public void The_row_shows_the_connection_the_tool_and_how_it_went(ToolCallStatus status, string? tail, string shown)
    {
        ToolCallRow row = Row(status, tail);

        (row.Tool, row.Target, row.TailText, row.CanOpen).ShouldBe(("Tool", "mail · send", shown, true));
        row.AccessibleName.ShouldStartWith("Tool mail · send, ");
        Tree(Bound(row)).OfType<ContentButton>().Single().IsEnabled.ShouldBeTrue();
    }

    [Theory]
    [InlineData(ToolCallStatus.Running)]
    [InlineData(ToolCallStatus.WaitingForYou)]
    public void A_row_that_is_not_over_does_not_open(ToolCallStatus status) => Row(status).CanOpen.ShouldBeFalse();

    /// <summary>DQ-298, DQ-299, DQ-307: the outcomes as the frame has them, the tool's name in ok, and what may have taken effect in warn.</summary>
    [Theory]
    [InlineData(ToolCallStatus.Succeeded, ToolCallDecision.AlwaysAllowed, ConnectionCallEnd.None, "always allowed \u00b7 done", "Color.TextSecondary", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.Succeeded, ToolCallDecision.AllowedOnce, ConnectionCallEnd.None, "allowed once \u00b7 done", "Color.TextSecondary", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.Failed, ToolCallDecision.AllowedOnce, ConnectionCallEnd.None, "allowed once \u00b7 failed", "Color.Danger", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.Failed, ToolCallDecision.AlwaysAllowed, ConnectionCallEnd.CutOff, "always allowed \u00b7 cut off", "Color.Warn", "Color.Warn")]
    [InlineData(ToolCallStatus.Interrupted, ToolCallDecision.AlwaysAllowed, ConnectionCallEnd.CutOff, "always allowed \u00b7 cut off", "Color.Warn", "Color.Warn")]
    [InlineData(ToolCallStatus.Interrupted, ToolCallDecision.AllowedByThreadAllowance, ConnectionCallEnd.NotDelivered, "allowed for this thread \u00b7 not delivered", "Color.Warn", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.Interrupted, ToolCallDecision.None, ConnectionCallEnd.CutOff, "cut off", "Color.Warn", "Color.Warn")]
    [InlineData(ToolCallStatus.Refused, ToolCallDecision.AllowedOnce, ConnectionCallEnd.None, "refused", "Color.Warn", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.Denied, ToolCallDecision.AlwaysAllowed, ConnectionCallEnd.None, "denied", "Color.Warn", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.WaitingForYou, ToolCallDecision.AllowedOnce, ConnectionCallEnd.None, "waiting for you", "Color.Warn", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.Interrupted, ToolCallDecision.None, ConnectionCallEnd.None, "interrupted", "Color.TextSecondary", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.Denied, ToolCallDecision.DeniedByYou, ConnectionCallEnd.None, "denied by you", "Color.Warn", "Color.TextSecondary")]
    public void The_outcome_says_how_far_the_call_got(ToolCallStatus status, ToolCallDecision decision, ConnectionCallEnd end, string word, string colour, string tail)
    {
        ToolCallItem item = new(1, "mail__send", ToolKind.Connection, "mail \u00b7 send", status, "Said.", decision) { CallEnd = end };
        ToolCallRow row = new(item, GroupPosition.Only);

        (row.StatusText, row.StatusColourRole, row.TailColourRole, row.NameColourRole).ShouldBe((word, colour, tail, "Color.Ok"));
        row.AccessibleName.ShouldBe("Tool mail \u00b7 send, " + word);

        ToolCallRow running = Row(ToolCallStatus.Running);
        running.Update(item);
        running.StatusText.ShouldBe(word);
    }

    /// <summary>DQ-462, H-S20: what the server said is in its box once the row is open; that a call may have taken effect is Saffron's to say, and stays whatever the server wrote.</summary>
    [Theory]
    [InlineData(ToolCallStatus.Failed, ConnectionCallEnd.None, "The server says: first\nboom.", 0)]
    [InlineData(ToolCallStatus.Failed, ConnectionCallEnd.None, "The server says: boom.", 1)]
    [InlineData(ToolCallStatus.Failed, ConnectionCallEnd.None, "It didn't work.\nboom.", 2)]
    [InlineData(ToolCallStatus.Failed, ConnectionCallEnd.CutOff, "It stopped. It may have taken effect, boom.", 1)]
    [InlineData(ToolCallStatus.Interrupted, ConnectionCallEnd.CutOff, "Cut off. It may have taken effect, boom.", 1)]
    [InlineData(ToolCallStatus.Refused, ConnectionCallEnd.None, "boom", 1)]
    public void An_open_call_gives_what_the_server_said_once(ToolCallStatus status, ConnectionCallEnd end, string tail, int left)
    {
        LinesOnceOpen(["first", "boom."], status, end, tail).ShouldBe(left);
    }

    /// <summary>Infosec, L-3 of round H: a line of Saffron's own never goes because the server's answer ends as it does.</summary>
    [Theory]
    [InlineData(".", "It didn't work.", 1)]
    [InlineData(".", "The server says: It didn't work.", 1)]
    [InlineData("It didn't work.", "It didn't work.", 1)]
    [InlineData(".", "The server says: .", 0)]
    public void Only_the_very_line_that_saffron_made_of_the_answer_goes(string answer, string tail, int left) =>
        LinesOnceOpen([answer], ToolCallStatus.Failed, ConnectionCallEnd.None, tail).ShouldBe(left);

    private static int LinesOnceOpen(string[] answer, ToolCallStatus status, ConnectionCallEnd end, string tail)
    {
        ToolOutput kept = new(answer, Truncated: false) { Input = [Input] };
        ToolCallRow row = new(new ToolCallItem(1, "mail__send", ToolKind.Connection, "mail \u00b7 send", status, tail) { CallEnd = end }, GroupPosition.Only, (_, show) => show(ToolCallRow.Kept(kept)));
        row.TailLines.Count.ShouldBe(tail.Split('\n').Length);

        row.ToggleCommand.Execute(null);

        return row.TailLines.Count;
    }

    /// <summary>Opened, the row has the input and the result as the card has its texts (DQ-307), and is as high as they are.</summary>
    [Fact]
    public void An_opened_row_has_the_input_and_the_result_in_boxes()
    {
        List<string> copied = [];
        ToolOutput kept = new(["**two**", "[a](http://x)"], Truncated: false) { Input = [Input] };
        ToolCallRow row = new(new ToolCallItem(1, "mail__send", ToolKind.Connection, "mail \u00b7 send", ToolCallStatus.Succeeded, null), GroupPosition.Only, (_, show) => show(ToolCallRow.Kept(kept))) { CopyText = copied.Add };
        View view = Bound(row);
        double closed = Laid(view);
        Tree(view).OfType<ReadBox>().ShouldBeEmpty();

        row.ToggleCommand.Execute(null);

        ReadBox[] boxes = [.. Tree(view).OfType<ReadBox>()];
        boxes.Select(HeadingOf).ShouldBe(["Input", "Result"]);
        boxes.Select(box => TextOf(box).Text).ShouldBe([Input, "**two**\n[a](http://x)"]);
        boxes.Select(SemanticProperties.GetDescription).ShouldBe([$"Input, {Input.Length} characters", "Result, 21 characters"]);
        row.AccessibleName.ShouldEndWith(", input and result shown");
        Laid(view).ShouldBeGreaterThan(closed + boxes.Sum(box => box.Height));
        Tree(boxes[1]).OfType<ContentButton>().Single().Activate();
        copied.ShouldBe(["**two**\n[a](http://x)"]);

        row.ToggleCommand.Execute(null);
        boxes.ShouldAllBe(box => !((View)box.Parent).IsVisible);
        Laid(view).ShouldBe(closed);
    }

    /// <summary>The next row's part of the box lies over this one's end: the ring of the box that has the keyboard has to end above it.</summary>
    [Theory]
    [InlineData(GroupPosition.First)]
    [InlineData(GroupPosition.Middle)]
    public void The_next_row_lies_over_no_part_of_a_boxs_ring(GroupPosition position)
    {
        ToolCallItem item = new(1, "mail__send", ToolKind.Connection, "mail \u00b7 send", ToolCallStatus.Succeeded, null);
        ToolCallRow row = new(item, position, (_, show) => show(ToolCallRow.Kept(new ToolOutput(["two"], Truncated: false) { Input = [Input] })));
        View view = Bound(row);
        row.ToggleCommand.Execute(null);
        double high = Laid(view);

        ReadBox last = Tree(view).OfType<ReadBox>().Last();
        double end = last.Height;
        for (Element? at = last; at is VisualElement element && !ReferenceEquals(element, view); at = at.Parent)
        {
            end += element.Y;
        }

        (high - end).ShouldBeGreaterThanOrEqualTo(ButtonStates.FocusRingGap + ButtonStates.FocusRingWidth + Metrics.ToolBox.FillOverlap);
    }

    /// <summary>Infosec L-1: the row's word leaves out who allowed a call that didn't end well; opened, it says so whatever came of it.</summary>
    [Theory]
    [InlineData(ToolCallDecision.AllowedOnce, "You allowed this call once.")]
    [InlineData(ToolCallDecision.AllowedByThreadAllowance, "You allowed this tool in this thread.")]
    [InlineData(ToolCallDecision.AlwaysAllowed, "This tool is set to Allow.")]
    [InlineData(ToolCallDecision.None, "")]
    [InlineData(ToolCallDecision.DeniedByYou, "")]
    public void An_opened_row_says_who_allowed_the_call(ToolCallDecision decision, string says)
    {
        foreach ((ToolCallStatus status, ConnectionCallEnd end) in new[]
        {
            (ToolCallStatus.Succeeded, ConnectionCallEnd.None), (ToolCallStatus.Failed, ConnectionCallEnd.None), (ToolCallStatus.Interrupted, ConnectionCallEnd.CutOff), (ToolCallStatus.Interrupted, ConnectionCallEnd.NotDelivered),
        })
        {
            ToolCallItem item = new(1, "mail__send", ToolKind.Connection, "mail \u00b7 send", status, "Said.", decision) { CallEnd = end };
            ToolCallRow row = new(item, GroupPosition.Only, (_, show) => show(ToolCallRow.Kept(new ToolOutput(["two"], Truncated: false) { Input = [Input] })));
            View view = Bound(row);
            Tree(view).OfType<Label>().ShouldNotContain(label => DesignId.GetId(label) == TranscriptRowTemplate.ToolAllowedById);

            row.ToggleCommand.Execute(null);

            Label line = Part<Label>(view, TranscriptRowTemplate.ToolAllowedById);
            (line.Text, line.IsVisible).ShouldBe((says, says.Length > 0));
        }
    }

    /// <summary>Infosec L-1 again, where nothing of the call was kept: who allowed it is known all the same, as Saffron's own note.</summary>
    [Theory]
    [InlineData(ToolKind.Connection, ToolCallDecision.AllowedOnce, "You allowed this call once.|No output kept.")]
    [InlineData(ToolKind.Connection, ToolCallDecision.None, "No output kept.")]
    [InlineData(ToolKind.Command, ToolCallDecision.AllowedOnce, "No output kept.")]
    public void An_opened_row_with_nothing_kept_says_who_allowed_the_call_too(ToolKind kind, ToolCallDecision decision, string shown)
    {
        ToolCallItem item = new(1, "mail__send", kind, "mail \u00b7 send", ToolCallStatus.Interrupted, null, decision);
        foreach (ToolOutputReader? read in new ToolOutputReader?[] { null, (_, show) => show(ToolCallRow.Kept(null)) })
        {
            ToolCallRow row = new(item, GroupPosition.Only, read);

            row.ToggleCommand.Execute(null);

            OutputLine[] lines = [.. row.OutputRows.Rows];
            string.Join('|', lines.Select(line => line.Text)).ShouldBe(shown);
            lines.ShouldAllBe(line => line.IsNote);
        }
    }

    [Theory]
    [InlineData("", false, "No output.", "No output.")]
    [InlineData("one", true, "one\nCut here. There was more.", "Cut here. There was more.")]
    [InlineData("Cut here. There was more.", false, "Cut here. There was more.", null)]
    public void What_saffron_says_of_an_answer_is_marked_as_its_own(string answer, bool cut, string shown, string? mark)
    {
        MarkedText result = ToolCallRow.Kept(new ToolOutput(answer.Length == 0 ? [] : [answer], cut) { Input = ["{}"] }).Result!;

        result.Text.ShouldBe(shown);
        result.Marks.Select(at => result.Text.Substring(at.Start, at.Length)).ShouldBe(mark is null ? [] : [mark]);
    }

    private static double Laid(View view) => SeenCard.Lay(view).Height;

    // --- allowed in the thread

    [Fact]
    public async Task A_tool_allowed_in_the_thread_is_listed_and_can_be_taken_back()
    {
        ThreadId id = new("t1");
        ConnectionAllowance send = new("mail", "send", "mail · send"), lost = new("mail", "find", "mail · find");
        ThreadHeader header = new(id, "Look", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false);
        ComposerState held = new(SendBlock.None, [PermissionChip]) { Allowances = [ThreadAllowance.Reading], ConnectionAllowances = [send], ConnectionAllowancesNotSaved = [lost] };
        _harness.World.Threads.AddThread(header, [], held);
        ThreadViewModel thread = _harness.Ui.Run(() => new ThreadViewModel(_harness.Services, id));
        string[] listed = _harness.Ui.Run(() =>
        {
            thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, [], 1, HasOlder: false, held, Approval: null))]));
            thread.Composer.Chips.Single().Command!.Execute(null);
            return thread.Composer.AllowanceList.Shown.Select(item => item.IsSection ? "#" + item.Label : item.Label + "/" + item.Trailing).ToArray();
        });

        listed.ShouldBe(["#Allowed for this thread", "Reading/Remove", "mail · send/Remove", "#Removal not saved", "mail · find/Try again"]);
        thread.Composer.AllowanceSummary.ShouldBe("Allowed for this thread: Reading · mail · send");
        IAsyncRelayCommand remove = _harness.Ui.Run(() => (IAsyncRelayCommand)thread.Composer.AllowanceList.Shown.Single(item => item.Label == "mail · send").Command!);
        await _harness.Ui.RunAsync(() => remove.ExecuteAsync(null));

        _harness.World.Threads.WithdrawnTools.ShouldBe([(id, send)]);
        _harness.Ui.Run(() => thread.Composer.IsAllowanceListOpen).ShouldBeFalse();
        _harness.World.Threads.Withdrawn.ShouldBeEmpty();
    }

    [Fact]
    public void A_tool_alone_gives_the_permission_chip_its_list()
    {
        ComposerViewModel composer = new(ComposerForm.Reply, _harness.Providers, _ => Task.CompletedTask, () => { });
        composer.Apply(new ComposerState(SendBlock.None, [PermissionChip]) { ConnectionAllowances = [new ConnectionAllowance("mail", "send", "mail · send")] });

        composer.Chips.Single().HasMenu.ShouldBeTrue();
        composer.Chips.Single().Command!.Execute(null);
        composer.IsAllowanceListOpen.ShouldBeTrue();

        composer.Apply(new ComposerState(SendBlock.None, [PermissionChip]));
        (composer.IsAllowanceListOpen, composer.Chips.Single().HasMenu).ShouldBe((false, false));
    }
}
