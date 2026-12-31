using Saffron.Contracts.Threads;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;
using static Saffron.UI.Tests.Selecting.SaidRows;
using static Saffron.UI.Tests.Selecting.SelectionBench;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-14, AC-25 and AC-26: what a card, a header and a returned block copy, as text and as Markdown.</summary>
public sealed class SaidTextTests
{
    private const string Codes = "It holds codes in place of hidden characters.";
    private const string Canary = "CANARY-7f3a";

    private static readonly MarkdownDouble Markdown = new();

    [Theory]
    [InlineData("command of a workflow", """
        Build with review wants to run a command

        test · From this project's .saffron/commands.yml

        npm install

        Starts in src/app

        Because it
        needs it.

        Every command asks first in this thread.
        """)]
    [InlineData("connection with much to read", """
        The assistant wants to use notes

        Tool  find

        An earlier call of this tool was cut off and may have taken effect. Check before you allow another.

        This tool changed since you set it to Allow: its description is another now.

        The server describes it as
        Finds [3 blank lines] notes.

        Cut here. There was more, and the agent doesn't get it either.

        What the tool takes, as the server gives it
        {
        """)]
    [InlineData("network of a workflow that reaches sockets", """
        The agent wants to run a command

        test · From this project's .saffron/commands.yml

        npm install

        In src/app/

        Every command asks first in this thread.

        This command asks for the network.

        The agent says: I need
        the list.

        With the network it can reach:

        - the internet
        - your local network
        - services on this computer, which may let it act as you
        - abstract sockets on this computer, such as the display's, which may let it act as you

        The folders the sandbox hides stay hidden.
        """)]
    [InlineData("gate of commands", """
        Accept this project's commands?

        Accepted commands are listed to this project's agents and can be allowed for a thread. While a model answers for you, they run without asking.

        From this project's .saffron/commands.yml
        build  dotnet build

        Named by an agent
        test  npm test
          --all
          Not used while this project's .saffron/commands.yml sets this name.

        Not now leaves
        """)]
    [InlineData("gate of a check with its line", """
        The check fails before any change.

        Saffron ran it before the first step, so what fails here was already failing.

        check · Detected by Saffron

        npm test \u{202E}

        Its last lines
        And 5 earlier lines.
        one failed

        2 passed

        The workflow
        """)]
    [InlineData("search that found none", "SAFFRON  Find this project's commands  Nothing found\nNo build or test command was found. The workflow goes on without a check.")]
    [InlineData("step", "STEP 2 · ROUND 2  developer  opus  Done  · loop stopped: no change")]
    [InlineData("commit", "Committed a1b2c3d  Fix it  main  14:41")]
    [InlineData("retried with a note", "Retried  14:32\nTry the\nother one")]
    [InlineData("returned", "RETURNED  8 fields\n\nsummary  Done.\na_name_that_is_longer_than_its_column  Set by the reviewer.\n  42\ntail  And 5 earlier lines.\n  one\n  \n  three\nstatus  changes_requested")]
    public async Task A_row_copies_what_it_says_in_the_order_it_is_read(string kind, string begins) => (await AllOfAsync(Makers[kind]())).ShouldStartWith(begins);

    /// <summary>AC-14: a code stands for a character nobody sees, and the one who pastes it is told; what only looks like one is what it is.</summary>
    [Theory]
    [InlineData("command")]
    [InlineData("name")]
    [InlineData("reason")]
    [InlineData("folder")]
    [InlineData("tool")]
    [InlineData("input")]
    [InlineData("description")]
    [InlineData("takes")]
    [InlineData("blocked")]
    [InlineData("accepted line")]
    [InlineData("check's line")]
    [InlineData("check's output")]
    [InlineData("output")]
    [InlineData("output on a card")]
    [InlineData("json")]
    public async Task A_copy_that_holds_a_code_says_so(string where)
    {
        const string code = @"a\u{202E}b\u{200B}\u{E0041}";
        ApprovalCard much = MuchToRead(50);
        TranscriptRow row = where switch
        {
            "command" => Approval(Command(50, code)),
            "name" => Approval(Command(50) with { Source = new RunCommandSource(code, AgentOrigin.Project) }),
            "reason" => Approval(Command(50) with { Reason = code }),
            "folder" => Approval(Command(50) with { StartFolder = code }),
            "tool" => Approval(Connection(50) with { Connection = Connection(50).Connection! with { Tool = code } }),
            "input" => Approval(Connection(50, code)),
            "description" => Approval(much with { Connection = much.Connection! with { Description = code, DescriptionMarks = [] } }),
            "takes" => Approval(much with { Connection = much.Connection! with { Takes = code } }),
            "accepted line" => Question(new GateCard(50, "commands", [], [GateAnswers.Accept, GateAnswers.NotNow])
            {
                Kind = GateCardKind.ProjectCommands,
                Commands = [new CommandToAccept("test", code, ProjectCommandOrigin.Repository)],
            }),
            "check's line" => Question(Check(50) with { CheckLine = code }),
            "check's output" => Question(Check(50) with { Shown = [Output(code)] }),
            "output" => new ReturnedRow(new ReturnedItem(50, [Output(code)]) { MayHoldCodes = false }),
            "output on a card" => Question(Gate(50) with { Shown = [Output(code)] }),
            "json" => AsJson(new ReturnedItem(50, [Output("none") with { MayHoldCodes = false }], "{\n  \"output\": \"" + code + "\"\n}")),
            _ => Question(new RoundsCard(50, 2, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText(code, []) }),
        };
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));

        (await bench.CopyAsync())!.ShouldContain(code);
        bench.Selection.Notice.ShouldBe(Codes);

        await bench.CopyAsync(isMoreThanShown: true);
        bench.Selection.Notice.ShouldEndWith(", more than the screen shows. " + Codes);

        await bench.Selection.CopyAsync(isMoreThanShown: false, Markdown);
        bench.Selection.Notice.ShouldBe(Codes);
    }

    [Fact]
    public async Task What_only_looks_like_a_code_is_not_said_to_be_one()
    {
        ApprovalCardRow row = Approval(Command(50, @"echo '\u{202E}'") with { InputMayHoldCodes = false });
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));

        (await bench.CopyAsync())!.ShouldContain(@"echo '\u{202E}'");

        bench.Selection.Notice.ShouldBeEmpty();
    }

    /// <summary>AC-14: what an agent returned has U+FFFD for a character nobody sees, so a code in it is the agent's own text; so is one in a line that is shown as it runs.</summary>
    [Theory]
    [InlineData("field")]
    [InlineData("json")]
    [InlineData("accepted line")]
    public async Task What_an_agent_wrote_as_a_code_is_not_said_to_be_one(string where)
    {
        const string own = @"\u{202E}";
        TranscriptRow row = where switch
        {
            "field" => new ReturnedRow(new ReturnedItem(50, [Output(own) with { MayHoldCodes = false }])),
            "json" => AsJson(new ReturnedItem(50, [Output("none") with { MayHoldCodes = false }], own) { MayHoldCodes = false }),
            _ => Question(new GateCard(50, "commands", [], [GateAnswers.Accept])
            {
                Kind = GateCardKind.ProjectCommands,
                Commands = [new CommandToAccept("test", own, ProjectCommandOrigin.Repository) { MayHoldCodes = false }],
            }),
        };
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));

        (await bench.CopyAsync())!.ShouldContain(own);

        bench.Selection.Notice.ShouldBeEmpty();
    }

    private static ReturnedRow AsJson(ReturnedItem item)
    {
        ReturnedRow row = new(item);
        row.ToggleJsonCommand.Execute(null);
        return row;
    }

    private static ReturnedField Output(string line) => new("output", ReturnedValueKind.Text, [line]);

    /// <summary>AC-14: the notice is of what is copied, not of the rest of the card.</summary>
    [Fact]
    public async Task A_part_without_a_code_says_nothing_of_one()
    {
        ApprovalCardRow row = Approval(Command(50, @"echo \u{202E}"));
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), At(row, 4, UI.Selecting.CardTexts.Command));

        (await bench.CopyAsync())!.ShouldEndWith("\n\necho");

        bench.Selection.Notice.ShouldBeEmpty();
    }

    /// <summary>AC-26: what is literal in a card is a block of code, and Saffron's words around it are text.</summary>
    [Fact]
    public async Task As_Markdown_a_command_an_input_and_a_returned_value_are_code()
    {
        (await AsMarkdownAsync(Approval(Command(50, "npm install *")))).ShouldStartWith("text:The agent wants to run a command|lines:npm install *|text:Every command asks first");
        (await AsMarkdownAsync(Approval(Connection(50)))).ShouldContain("|lines:{\"q\": 1}|text:");
        (await AsMarkdownAsync(Makers["returned"]())).ShouldStartWith("text:RETURNED  8 fields|lines:summary  Done.\n");
        (await AsMarkdownAsync(Makers["returned as JSON"]())).ShouldStartWith("text:RETURNED  8 fields|lines:{\n  \"a\": ");
        (await AsMarkdownAsync(Makers["gate"]())).ShouldContain("|lines:summary  Done.\n");
        (await AsMarkdownAsync(Makers["step"]())).ShouldBe("text:" + await AllOfAsync(Makers["step"]()));
    }

    /// <summary>AC-25: the text of a card or of what an agent returned is in no name of what holds it, nor in what is said or logged.</summary>
    [Fact]
    public async Task Nothing_that_names_itself_holds_a_cards_text()
    {
        TranscriptRow[] rows =
        [
            Approval(Command(50, Canary) with { Reason = Canary }), Approval(Connection(50, Canary)),
            Approval(MuchToRead(50) with { Connection = MuchToRead(50).Connection! with { Description = Canary, DescriptionMarks = [], Takes = Canary } }),
            new ReturnedRow(new ReturnedItem(60, [new ReturnedField("summary", ReturnedValueKind.Text, [Canary])], "{\"summary\": \"" + Canary + "\"}")),
            Question(Gate(70) with { Shown = [new ReturnedField("summary", ReturnedValueKind.Text, [Canary])] }),
        ];
        foreach (TranscriptRow row in rows)
        {
            using SelectionBench bench = new(row);
            bench.Clipboard.Throws = true;
            bench.Selection.Select(StartOf(row), EndOf(row));
            await bench.CopyAsync(isMoreThanShown: true);
            UI.Selecting.RowText text = row.TextAt(Width)!;

            string.Concat(text.Parts.Select(part => part.Text)).ShouldContain(Canary);
            new object[] { row, text, row.Selected!.Value, EndOf(row), new UI.Selecting.SelectedRow(text, row.Selected.Value, true) }.Concat(text.Parts).Select(one => one.ToString())
                .Concat(bench.Said).Concat(bench.Failures).ShouldAllBe(said => !said!.Contains(Canary));
        }
    }

    private static async Task<string> AllOfAsync(TranscriptRow row)
    {
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));
        return (await bench.CopyAsync())!;
    }

    private static async Task<string> AsMarkdownAsync(TranscriptRow row)
    {
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));
        await bench.Selection.CopyAsync(isMoreThanShown: false, Markdown);
        return bench.Copied[^1];
    }
}
