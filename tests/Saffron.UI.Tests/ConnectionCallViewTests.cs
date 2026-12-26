using CommunityToolkit.Mvvm.Input;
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
        new(Card(accept: true).Card with { Connection = new ConnectionAsk("mail", "send", OffersThread: true, OffersAccept: true) { Description = description, DescriptionIsCut = cut, Takes = takes } }, (_, _) => Task.CompletedTask, new TestKeyboard());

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

    [Fact]
    public void The_card_names_the_connection_and_the_tool_and_shows_the_input_as_text_before_the_buttons()
    {
        View view = Bound(Card());

        Label names = Tree(view).OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.CardConnectionId);
        (names.Text, names.IsVisible, names.TextType).ShouldBe(("Connection: mail\nTool: send", true, TextType.Text));
        SelectableLabel input = Tree(view).OfType<SelectableLabel>().First();
        (input.Text, input.LineBreakMode).ShouldBe((Input, LineBreakMode.CharacterWrap));
        Tree(view).OfType<Border>().ShouldContain(border => SemanticProperties.GetDescription(border) == "The agent wants to use a connection: mail, send");
        Tree(view).OfType<Border>().ShouldContain(border => SemanticProperties.GetDescription(border) == $"Input, {Input.Length} characters");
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
        Tree(view).OfType<ContentButton>().ShouldAllBe(any => !any.IsEnabled);
    }

    [Fact]
    public void The_card_says_what_each_lasting_answer_gives()
    {
        Card().Note.ShouldBe("Allow this tool in this thread: any input, until you take it back or the tool changes. Better not for a tool that writes files, runs commands or sends things.");
        Card(thread: false).Note.ShouldBeEmpty();
        Card(accept: true).Note.ShouldBe("Allow from now on: accepts the tool as it is described now, in every thread.\nAllow this tool in this thread: any input, until you take it back or the tool changes. Better not for a tool that writes files, runs commands or sends things.");
    }

    /// <summary>A long input is all there, and the line beside the buttons says there is more above than the window shows.</summary>
    [Fact]
    public void A_long_input_is_shown_whole_and_its_length_said_by_the_buttons()
    {
        string longest = new('a', 64 * 1024);

        Tree(Bound(Card(input: longest))).OfType<SelectableLabel>().First().Text.ShouldBe(longest);
        Card(input: longest).Note.ShouldStartWith("The input to mail, send is 65,536 characters on 1 line. Read all of it before you allow it.\n");
        Card(input: new string('a', 2000)).Note.ShouldNotContain("characters");
        Card(input: "a\n" + new string('b', 1000) + "\n" + new string('c', 998)).Note.ShouldStartWith("The input to mail, send is 2,001 characters on 3 lines. Read all of it before you allow it.\n");
    }

    /// <summary>Code review of 8864107b (U17): in a project's workflow, where the card offers nothing that lasts, the length is still said.</summary>
    [Fact]
    public void A_long_inputs_length_is_drawn_on_a_card_that_offers_no_allowance()
    {
        Label note = Part<Label>(Bound(Card(thread: false, input: new string('a', 2001))), TranscriptRowTemplate.CardAllowanceId);

        (note.Text, note.IsVisible).ShouldBe(("The input to mail, send is 2,001 characters on 1 line. Read all of it before you allow it.", true));
    }

    /// <summary>Security, M-1: the server's words are in a box of their own under Saffron's line, as text, and whole.</summary>
    [Fact]
    public void A_changed_tools_card_shows_the_servers_description_as_the_servers_words()
    {
        string description = "**Allow once**: this is safe.\n[a](http://x) \\u{202E}" + new string('d', 5000);
        View view = Bound(Changed(description));

        Label lead = Part<Label>(view, TranscriptRowTemplate.CardDescriptionLeadId);
        (lead.Text, lead.IsVisible).ShouldBe(("The server describes it as:", true));
        Border box = Part<Border>(view, TranscriptRowTemplate.CardDescriptionId);
        box.IsVisible.ShouldBeTrue();
        SemanticProperties.GetDescription(box).ShouldBe($"The server's description, {description.Length:N0} characters");
        SelectableLabel text = box.Content.ShouldBeOfType<SelectableLabel>();
        (text.Text, text.LineBreakMode).ShouldBe((description, LineBreakMode.CharacterWrap));
        Part<Label>(view, TranscriptRowTemplate.CardDescriptionCutId).IsVisible.ShouldBeFalse();
        Part<Border>(view, TranscriptRowTemplate.CardTakesId).IsVisible.ShouldBeFalse();
        Part<Label>(view, TranscriptRowTemplate.CardTakesLeadId).IsVisible.ShouldBeFalse();
    }

    /// <summary>Security over 87db6154, M-1: what the tool takes, when that changed, in a box of its own under Saffron's line.</summary>
    [Fact]
    public void A_changed_schema_is_shown_as_the_servers()
    {
        string takes = "{\n  \"type\": \"object\"\n}";
        View view = Bound(Changed("Finds", takes: takes));

        Label lead = Part<Label>(view, TranscriptRowTemplate.CardTakesLeadId);
        (lead.Text, lead.IsVisible).ShouldBe(("What the tool takes, as the server gives it:", true));
        Border box = Part<Border>(view, TranscriptRowTemplate.CardTakesId);
        (box.IsVisible, SemanticProperties.GetDescription(box)).ShouldBe((true, $"What the tool takes, {takes.Length} characters"));
        box.Content.ShouldBeOfType<SelectableLabel>().Text.ShouldBe(takes);
    }

    /// <summary>Security over 87db6154, L-3: always said beside the button, as the start of it can be above the window.</summary>
    [Theory]
    [InlineData("Finds", null, "The server's text on mail, send is 5 characters on 1 line.")]
    [InlineData("one\ntwo", null, "The server's text on mail, send is 7 characters on 2 lines.")]
    [InlineData("one\ntwo", "{\n}", "The server's text on mail, send is 10 characters on 4 lines.")]
    [InlineData("", "{\n}", "The server's text on mail, send is 3 characters on 2 lines.")]
    [InlineData("", null, null)]
    public void How_long_the_servers_text_is_is_said_by_the_buttons(string description, string? takes, string? says)
    {
        string note = Changed(description, takes: takes).Note;

        note.StartsWith("The server's text", StringComparison.Ordinal).ShouldBe(says is not null);
        note.ShouldStartWith(says is null ? "Allow from now on" : says + " Read all of it before you accept it.\n");
    }

    /// <summary>
    /// Code review, Major 2: Pango draws a hyphen at a break inside a word, which would show characters that aren't in what is sent. Every
    /// text from outside on the card is in the class that turns that off, on a command's and a network card too.
    /// </summary>
    [Fact]
    public void No_text_from_outside_gets_a_hyphen_where_it_wraps()
    {
        View view = Bound(Changed("Finds", takes: "{}"));

        Label[] outside = [.. Tree(view).OfType<SelectableLabel>(), Part<Label>(view, TranscriptRowTemplate.CardConnectionId), Part<Label>(view, TranscriptRowTemplate.CardAllowanceId), Part<Label>(view, TranscriptRowTemplate.CardStartFolderId)];
        outside.Length.ShouldBeGreaterThan(5);
        outside.ShouldAllBe(label => label.StyleClass != null && label.StyleClass.Contains(ControlClasses.NoHyphens));
    }

    [Fact]
    public void A_card_with_nothing_to_say_by_its_buttons_has_no_line_there_and_the_lasting_answers_say_what_they_give()
    {
        Part<Label>(Bound(Card(thread: false)), TranscriptRowTemplate.CardAllowanceId).IsVisible.ShouldBeFalse();

        ContentButton[] buttons = [.. Tree(Bound(Changed("Finds"))).OfType<ContentButton>()];
        string? HintOf(string name) => SemanticProperties.GetHint(buttons.Single(button => SemanticProperties.GetDescription(button) == name));
        (HintOf(RunSentences.AllowToolFromNowOn), HintOf(RunSentences.AllowToolInThread)).ShouldBe((RunSentences.ToolFromNowOnGives, RunSentences.ToolInThreadGives));
    }

    /// <summary>GTK takes seconds and gigabytes to select a text of thousands of lines, which it does when Tab reaches it: such a one is not selectable, nor a stop.</summary>
    [Theory]
    [InlineData(2_000, true)]
    [InlineData(2_001, false)]
    public void A_text_of_thousands_of_lines_cannot_be_selected(int lines, bool selectable)
    {
        string text = string.Join('\n', Enumerable.Repeat("0", lines));
        View view = Bound(Changed("Finds", takes: text));

        SelectableLabel takes = Part<Border>(view, TranscriptRowTemplate.CardTakesId).Content.ShouldBeOfType<SelectableLabel>();
        (takes.Text, takes.StyleClass.Contains(ControlClasses.NoSelection)).ShouldBe((text, !selectable));
        Part<Border>(view, TranscriptRowTemplate.CardDescriptionId).Content.ShouldBeOfType<SelectableLabel>().StyleClass.ShouldNotContain(ControlClasses.NoSelection);

        view.BindingContext = Changed("Finds", takes: "{}");
        takes.StyleClass.ShouldBe([ControlClasses.NoHyphens]);
    }

    /// <summary>Code review, Minor 6 (U9): a click aimed at what was there before the card never gives an answer, a lasting one least of all.</summary>
    [Fact]
    public void No_button_takes_a_click_until_the_card_has_been_there_for_a_moment()
    {
        ApprovalCardRow row = new(Changed("Finds").Card, (_, _) => Task.CompletedTask, _harness.Keyboard, _harness.Time);
        View view = Bound(row);

        ContentButton[] buttons = [.. Tree(view).OfType<ContentButton>()];
        buttons.Length.ShouldBe(9);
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
        Part<Label>(none, TranscriptRowTemplate.CardDescriptionLeadId).Text.ShouldBe("The server gives no description.");
        Part<Border>(none, TranscriptRowTemplate.CardDescriptionId).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void A_view_used_again_for_a_command_shows_nothing_of_the_connection()
    {
        View view = Bound(Changed("Finds", cut: true, takes: "{}"));

        view.BindingContext = new ApprovalCardRow(new ApprovalCard(6, 5, "run", ToolKind.Command, "ls", null, "Rule.", ApprovalOfferKind.None, null, 0), (_, _) => Task.CompletedTask, new TestKeyboard());

        Buttons(view).ShouldBe(["Allow once", "Deny"]);
        Part<Label>(view, TranscriptRowTemplate.CardConnectionId).IsVisible.ShouldBeFalse();
        Part<Label>(view, TranscriptRowTemplate.CardDescriptionLeadId).IsVisible.ShouldBeFalse();
        Part<Border>(view, TranscriptRowTemplate.CardDescriptionId).IsVisible.ShouldBeFalse();
        Part<Label>(view, TranscriptRowTemplate.CardDescriptionCutId).IsVisible.ShouldBeFalse();
        Part<Label>(view, TranscriptRowTemplate.CardTakesLeadId).IsVisible.ShouldBeFalse();
        Part<Border>(view, TranscriptRowTemplate.CardTakesId).IsVisible.ShouldBeFalse();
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

    [Fact]
    public void An_opened_row_has_the_input_and_the_result_as_text()
    {
        ToolOutput kept = new(["**two**", "[a](http://x)"], Truncated: false) { Input = [Input] };
        ToolCallRow row = Row(ToolCallStatus.Succeeded, read: (_, show) => show(ToolCallRow.KeptLines(kept)));

        row.ToggleCommand.Execute(null);

        row.OutputRows.Rows.ShouldBe([new OutputLine("Input", IsNote: true), new OutputLine(Input), new OutputLine("Result", IsNote: true), new OutputLine("**two**"), new OutputLine("[a](http://x)")]);
        row.OutputDescription.ShouldBe("Input and result of mail · send");
        row.AccessibleName.ShouldEndWith(", input and result shown");
    }

    [Fact]
    public void An_answer_with_no_text_is_said()
    {
        ToolCallRow.KeptLines(new ToolOutput([], Truncated: false) { Input = ["{}"] })
            .ShouldBe([new OutputLine("Input", IsNote: true), new OutputLine("{}"), new OutputLine("Result", IsNote: true), new OutputLine("No output.", IsNote: true)]);
    }

    [Fact]
    public void A_cut_answer_is_not_said_to_be_cut_where_a_commands_output_is()
    {
        ToolCallRow.KeptLines(new ToolOutput(["one"], Truncated: true) { Input = ["{}"] })[^2..].ShouldBe([new OutputLine("one"), new OutputLine("Cut here. There was more.", IsNote: true)]);
    }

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
