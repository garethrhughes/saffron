using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Text;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0041, AC-4 (infosec S-1): a splitter that throws ends no turn, loses no text and says nothing of the text. No input is
/// known that makes the real one throw, so these give the engine one that does.
/// </summary>
public sealed class ReplyFallbackTests : IAsyncDisposable
{
    private const string Canary = "canaryword";

    /// <summary>Three deltas, and the call that ends the message is the fourth.</summary>
    private static readonly string[] Parts = [$"First **{Canary}**\n\n- sec", "ond\n\nth", "ird *x*"];
    private static readonly string Whole = string.Concat(Parts);
    private const int CompleteCall = 4;

    private readonly EngineFixture _fixture = new();
    private readonly List<ThrowingSplitter> _splitters = [];

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(CompleteCall)]
    public async Task The_turn_goes_on_and_the_reply_is_whole(int throwAt)
    {
        await StartAsync(throwAt);
        TurnGate streamed = new();
        FakeTurn turn = new FakeTurn().Session().Emit(new MessageStarted());
        foreach (string part in Parts)
        {
            turn.Emit(new TextDelta(part));
        }

        _fixture.Provider.Enqueue(turn.Wait(streamed).Emit(new MessageCompleted(Whole))
            .Emit(new ToolCallStarted("call-1", "Read", ToolEffect.Reads, "notes.md", "{}", ToolVerdict.Allowed)).Emit(new ToolResult("call-1", ToolOutcome.Succeeded, "ok", OmittedBlocks: 0))
            .Emit(new MessageStarted()).Emit(new TextDelta("Then **more**.")).Emit(new MessageCompleted("Then **more**.")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView early = _fixture.Observe(thread);
        await streamed.Reached.WaitAsync(Patience.Limit, Token);
        await using ThreadView late = _fixture.Observe(thread);
        await late.WaitForAsync(seen => seen.Header is not null);
        long seq = late.Items[1].Seq;
        if (throwAt < CompleteCall)
        {
            late.TextOf(seq).ShouldBe(Whole, "plain source, all of it");
        }

        string shown = late.TextOf(seq);
        await early.WaitForAsync(seen => seen.Items.Count > 1 && seen.TextOf(seq) == shown);

        streamed.Release();
        await early.WaitForStateAsync(ThreadState.Done);
        await late.WaitForStateAsync(ThreadState.Done);

        foreach (ThreadView view in new[] { early, late })
        {
            view.Items.Select(item => item.GetType()).ShouldBe([typeof(UserMessageItem), typeof(AgentMessageItem), typeof(ToolCallItem), typeof(AgentMessageItem)]);
            AgentMessageItem reply = (AgentMessageItem)view.Items[1];
            (reply.IsStreaming, reply.WasInterrupted).ShouldBe((false, false));
            Lines(reply.Blocks).ShouldBe(Lines(BlockParser.ParseMessage(Whole)));
            Lines(((AgentMessageItem)view.Items[3]).Blocks).ShouldBe(Lines(BlockParser.ParseMessage("Then **more**.")), "the next message has a splitter of its own");
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.text') FROM event WHERE kind = 'message' AND seq > 1 ORDER BY seq").ShouldBe([Whole, "Then **more**."]);
        _fixture.Column("SELECT state FROM thread").ShouldBe(["done"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
        _splitters[0].UsedAfterItThrew.ShouldBeFalse();
        await LogsOnceAndNoTextAsync();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task An_interrupted_reply_keeps_its_text(int throwAt)
    {
        await StartAsync(throwAt);
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta(Parts[0])).Emit(new TextDelta(Parts[1])).Wait(hold));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await hold.Reached.WaitAsync(Patience.Limit, Token);

        await _fixture.Engine.Threads.PauseAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);

        string text = Parts[0] + Parts[1];
        AgentMessageItem reply = view.Items.OfType<AgentMessageItem>().Single();
        (reply.IsStreaming, reply.WasInterrupted).ShouldBe((false, true));
        Lines(reply.Blocks).ShouldBe(Lines(BlockParser.ParseMessage(text)));
        _fixture.Column("SELECT json_extract(payload_json, '$.text') || json_extract(payload_json, '$.interrupted') FROM event WHERE kind = 'message' AND seq > 1").ShouldBe([text + "1"]);
        _fixture.Column("SELECT count(*) FROM message_in_flight").ShouldBe(["0"]);
        _splitters[0].UsedAfterItThrew.ShouldBeFalse();
        await LogsOnceAndNoTextAsync();
    }

    /// <summary>The finished message is read again in one go. When that fails too it is its text, and the log says so once.</summary>
    [Fact]
    public async Task A_reply_that_never_can_be_read_is_its_text_live_and_reopened()
    {
        _fixture.NewSplitter = () => new ThrowingSplitter(1);
        await _fixture.StartAsync();

        // Open before the reply comes: a view that opens after it reads the stored reply, and the log says so once more.
        TurnGate opened = new();
        FakeTurn turn = new FakeTurn().Session().Wait(opened).Emit(new MessageStarted());
        foreach (string part in Parts)
        {
            turn.Emit(new TextDelta(part));
        }

        _fixture.Provider.Enqueue(turn.Emit(new MessageCompleted(Whole)).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using (ThreadView first = _fixture.Observe(thread))
        {
            await first.WaitForAsync(seen => seen.Header is not null);
            opened.Release();
            await first.WaitForStateAsync(ThreadState.Done);
        }

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            view.TextOf(view.Items[1].Seq).ShouldBe(Whole);

            // The review's case: with no guard the message was never closed, and the next one failed with it.
            _fixture.Provider.Enqueue(FakeTurn.Reply("Second"));
            (await _fixture.Engine.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
            await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);
            view.TextOf(view.Items[3].Seq).ShouldBe("Second");
        }

        await _fixture.RestartAsync();
        await using ThreadView reopened = _fixture.Observe(thread);
        await reopened.WaitForAsync(seen => seen.Header is not null);

        reopened.TextOf(reopened.Items[1].Seq).ShouldBe(Whole);
        string[] lines = await LogLinesAsync();
        lines.Length.ShouldBe(5, "each of the two live replies once, and once each time the thread was opened with them");
        lines.ShouldAllBe(line => line.Contains("InvalidOperationException", StringComparison.Ordinal));
        EngineFixture.FilesContaining(_fixture.LogDirectory, Canary).ShouldBeEmpty();
    }

    /// <summary>Every cut and every call that can throw, with what each subscriber has at each step.</summary>
    [Fact]
    public void Whatever_the_cut_and_the_call_that_throws_the_subscribers_have_the_text_and_agree()
    {
        const string text = "a \U0001F600 b\r\n\rd\r\n> q\u202E\n\n```x\ncode\n```\n| a |\n|---|\n";
        for (int cut = 1; cut < 4; cut++)
        {
            string[] deltas = [.. text.Chunk(cut).Select(chunk => new string(chunk))];
            for (int throwAt = 1; throwAt <= deltas.Length + 1; throwAt++)
            {
                List<string> told = [];
                LiveMessage live = Live(throwAt, told);
                Replay early = new(live.Snapshot());
                string sent = string.Empty;
                for (int call = 1; call <= deltas.Length; call++)
                {
                    sent += deltas[call - 1];
                    early.Apply(live.Append(deltas[call - 1]));
                    early.Blocks.ShouldBe(new Replay(live.Snapshot()).Blocks, $"cut {cut}, throw {throwAt}, call {call}");
                    if (call >= throwAt)
                    {
                        string whole = char.IsHighSurrogate(sent[^1]) || sent[^1] == '\r' ? sent[..^1] : sent;
                        early.Blocks.ShouldBe([$"open Paragraph {HiddenCharacters.ReplaceInProse(whole.ReplaceLineEndings("\n"))}"]);
                    }
                }

                live.Text.ToString().ShouldBe(text);
                early.Apply(live.Close(text, interrupted: false));
                early.IsStreaming.ShouldBeFalse();
                early.Blocks.ShouldBe(Lines(BlockParser.ParseMessage(text)));
                told.ShouldBe(["InvalidOperationException"]);
            }
        }
    }

    /// <summary>The whole text is given out once, when the splitter throws, and never again until the message ends.</summary>
    [Fact]
    public void After_a_throw_only_what_is_new_is_given_out()
    {
        LiveMessage live = Live(2, []);
        live.Append("one ");

        live.Append("two ").ShouldHaveSingleItem().ShouldBeOfType<ItemReplaced>();
        live.Append("three ").ShouldBe([new TailTextAppended(4, 0, "three ")]);
        live.Append("four").ShouldBe([new TailTextAppended(4, 0, "four")]);
        live.Close("one two three four", interrupted: true).ShouldHaveSingleItem().ShouldBeOfType<ItemReplaced>().Item.ShouldBeOfType<AgentMessageItem>().WasInterrupted.ShouldBeTrue();
    }

    [Fact]
    public void A_splitter_that_cannot_even_be_made_is_one_that_throws()
    {
        List<string> told = [];
        LiveMessage live = new(4, 0, null, new ReplyReader(() => throw new InvalidOperationException(Canary), told.Add));

        Replay view = new(live.Snapshot());
        view.Apply(live.Append("a"));
        view.Apply(live.Close("a", interrupted: false));

        view.Blocks.ShouldBe(["Paragraph a"]);
        told.ShouldBe(["InvalidOperationException"]);
    }

    /// <summary>Review s-5: the message is whole before anyone is told, so telling can't leave it half changed.</summary>
    [Fact]
    public void A_telling_that_throws_leaves_the_message_whole()
    {
        LiveMessage live = Live(throwAt: 1, _ => throw new TimeoutException());

        Should.Throw<TimeoutException>(() => live.Append("a"));

        live.Append("b").ShouldHaveSingleItem().ShouldBeOfType<TailTextAppended>().Text.ShouldBe("b");
        new Replay(live.Snapshot()).Blocks.ShouldBe(["open Paragraph ab"]);
    }

    private static LiveMessage Live(int throwAt, List<string> told) => Live(throwAt, told.Add);

    private static LiveMessage Live(int throwAt, Action<string> tell)
    {
        bool isLive = true;
        return new LiveMessage(4, 0, "model", new ReplyReader(Next, tell));

        IBlockSplitter Next()
        {
            IBlockSplitter next = isLive ? new ThrowingSplitter(throwAt) : new BlockSplitter();
            isLive = false;
            return next;
        }
    }

    private async Task StartAsync(int throwAt)
    {
        // Only the first splitter throws: the one of the reply that streams.
        _fixture.NewSplitter = () =>
        {
            ThrowingSplitter next = new(_splitters.Count == 0 ? throwAt : int.MaxValue);
            _splitters.Add(next);
            return next;
        };
        await _fixture.StartAsync();
    }

    private async Task LogsOnceAndNoTextAsync()
    {
        (await LogLinesAsync()).ShouldHaveSingleItem().ShouldContain("InvalidOperationException");
        EngineFixture.FilesContaining(_fixture.LogDirectory, Canary).ShouldBeEmpty();
    }

    private async Task<string[]> LogLinesAsync() =>
        [.. (await Task.WhenAll(Directory.EnumerateFiles(_fixture.LogDirectory).Select(file => File.ReadAllLinesAsync(file, Token)))).SelectMany(lines => lines).Where(line => line.Contains("could not be read as Markdown", StringComparison.Ordinal))];

    private static string[] Lines(IReadOnlyList<TextBlock> blocks) =>
        [.. blocks.Select(block => (block.IsClosed ? string.Empty : "open ") + block.Kind + " " + string.Join('|', (block.Table is { } table ? table.Header.SelectMany(cell => cell.Spans) : block.Spans).Select(span => span.Text + (span.Style == SpanStyle.None ? string.Empty : span.Style))))];

    /// <summary>Gives out what the real one does, and at one call gives out some of it and throws, with the text in what it throws.</summary>
    private sealed class ThrowingSplitter(int throwAt) : IBlockSplitter
    {
        private readonly BlockSplitter _real = new();
        private int _calls;

        public bool UsedAfterItThrew => _calls > throwAt;

        public void Append(string text, List<SplitEvent> output) => Call(text, output, () => _real.Append(text, output));

        public void Complete(List<SplitEvent> output) => Call(Canary, output, () => _real.Complete(output));

        private void Call(string text, List<SplitEvent> output, Action real)
        {
            _calls++;
            if (_calls < throwAt)
            {
                real();
                return;
            }

            real();
            output.Add(new SplitEvent(SplitEventKind.Opened, 99, TextBlockKind.Code, string.Empty));
            throw new InvalidOperationException(text);
        }
    }

    /// <summary>A subscriber that holds the engine to its word: blocks open one after another, and only an open one takes text.</summary>
    private sealed class Replay(AgentMessageItem start)
    {
        private List<(TextBlock Block, StringBuilder? Tail)> _blocks = Read(start);

        public bool IsStreaming { get; private set; } = start.IsStreaming;

        public string[] Blocks => Lines([.. _blocks.Select(each => each.Tail is null ? each.Block : BlockParser.Tail(each.Block.Kind, each.Tail.ToString()))]);

        public void Apply(IReadOnlyList<ThreadDelta> deltas)
        {
            foreach (ThreadDelta delta in deltas)
            {
                switch (delta)
                {
                    case BlockOpened opened:
                        opened.BlockIndex.ShouldBe(_blocks.Count);
                        _blocks.ShouldAllBe(each => each.Tail == null);
                        _blocks.Add((new TextBlock(opened.Kind, [], IsClosed: false), new StringBuilder()));
                        break;
                    case TailTextAppended text:
                        _blocks[text.BlockIndex].Tail.ShouldNotBeNull().Append(text.Text);
                        break;
                    case BlockClosed closed:
                        _blocks[closed.BlockIndex].Tail.ShouldNotBeNull();
                        _blocks[closed.BlockIndex] = (closed.Block, null);
                        break;
                    case MessageClosed:
                        IsStreaming = false;
                        break;
                    default:
                        AgentMessageItem item = delta.ShouldBeOfType<ItemReplaced>().Item.ShouldBeOfType<AgentMessageItem>();
                        item.Model.ShouldBe(start.Model);
                        _blocks = Read(item);
                        IsStreaming = item.IsStreaming;
                        break;
                }
            }
        }

        private static List<(TextBlock Block, StringBuilder? Tail)> Read(AgentMessageItem item) =>
            [.. item.Blocks.Select(block => (block, block.IsClosed ? null : new StringBuilder(block.Spans[0].Text)))];
    }
}
