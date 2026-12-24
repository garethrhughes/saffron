using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>One block of a scripted reply: the plain source text that streams, and the parsed block that replaces it.</summary>
public sealed record ScriptedBlock(string Source, TextBlock Closed);

/// <summary>
/// Plays an agent's reply into a <see cref="FakeThreadService"/> the way the engine sends one: a streaming
/// message, then one batch per tick with at most one <see cref="TailTextAppended"/>, each block closed with
/// its parsed form as the next one opens, and the turn's closing deltas at the end. Time comes from the
/// <see cref="TimeProvider"/> it is given, so a test steps it and a fixture lets it run.
/// </summary>
public sealed class StreamScript
{
    /// <summary>The engine sends at most 30 batches a second per subscription.</summary>
    public static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(1000d / 30);

    public const double DefaultTokensPerSecond = 100;

    private readonly Lock _gate = new();
    private readonly FakeThreadService _threads;
    private readonly TimeProvider _time;
    private readonly ThreadId _thread;
    private readonly IReadOnlyList<ScriptedBlock> _blocks;
    private readonly IReadOnlyList<string>[] _tokens;
    private readonly double _tokensPerSecond;
    private ITimer? _timer;
    private long _startedAt;
    private long _seq;
    private int _block;
    private int _token;
    private int _emitted;
    private bool _opened;

    public StreamScript(FakeThreadService threads, TimeProvider time, ThreadId thread, IReadOnlyList<ScriptedBlock> blocks, double tokensPerSecond = DefaultTokensPerSecond)
    {
        _threads = threads;
        _time = time;
        _thread = thread;
        _blocks = blocks;
        _tokens = [.. blocks.Select(block => Tokens(block.Source))];
        _tokensPerSecond = tokensPerSecond;
    }

    /// <summary>Raised once, after the last delta of the reply was published.</summary>
    public event Action? Finished;

    public int BatchesPublished { get; private set; }

    /// <summary>Appends the streaming message and starts the clock. The thread must be working.</summary>
    public void Start()
    {
        lock (_gate)
        {
            _seq = _threads.NextSeq(_thread);
            _startedAt = _time.GetTimestamp();
            _threads.Publish(_thread, new ItemsAppended([new AgentMessageItem(_seq, [], IsStreaming: true, WasInterrupted: false)]));
            _timer = _time.CreateTimer(_ => Tick(), null, BatchInterval, BatchInterval);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>Whitespace stays with the word before it, so the tokens joined are the source exactly.</summary>
    public static IReadOnlyList<string> Tokens(string source)
    {
        List<string> tokens = [];
        int start = 0;
        for (int index = 1; index < source.Length; index++)
        {
            if (!char.IsWhiteSpace(source[index]) && char.IsWhiteSpace(source[index - 1]))
            {
                tokens.Add(source[start..index]);
                start = index;
            }
        }

        if (start < source.Length)
        {
            tokens.Add(source[start..]);
        }

        return tokens;
    }

    // A table's first line is a paragraph until its second one says otherwise (feature 0041, AC-5).
    private static TextBlockKind Opens(TextBlockKind closed) => closed == TextBlockKind.Table ? TextBlockKind.Paragraph : closed;

    private void Tick()
    {
        bool finished = false;
        lock (_gate)
        {
            if (_timer is null)
            {
                return;
            }

            if (_threads.HeaderOf(_thread) is not { State: ThreadState.Working })
            {
                // Paused or deleted: the engine has already closed the message.
                _timer.Dispose();
                _timer = null;
                return;
            }

            int due = (int)(_time.GetElapsedTime(_startedAt).TotalSeconds * _tokensPerSecond) - _emitted;
            List<ThreadDelta> deltas = [];
            while (due > 0 && _block < _blocks.Count)
            {
                if (!_opened)
                {
                    deltas.Add(new BlockOpened(_seq, _block, Opens(_blocks[_block].Closed.Kind)));
                    _opened = true;
                }

                IReadOnlyList<string> tokens = _tokens[_block];
                int take = Math.Min(due, tokens.Count - _token);
                if (take > 0)
                {
                    deltas.Add(new TailTextAppended(_seq, _block, string.Concat(tokens.Skip(_token).Take(take))));
                    _token += take;
                    _emitted += take;
                    due -= take;
                }

                if (_token < tokens.Count)
                {
                    break;
                }

                deltas.Add(new BlockClosed(_seq, _block, _blocks[_block].Closed));
                _block++;
                _token = 0;
                _opened = false;

                // At most one TailTextAppended per message per batch: the next block's text waits a tick.
                break;
            }

            if (_block == _blocks.Count)
            {
                ThreadHeader header = _threads.HeaderOf(_thread)!;
                deltas.Add(new MessageClosed(_seq, WasInterrupted: false));
                deltas.Add(new HeaderChanged(header with { State = ThreadState.Done, Reason = ThreadStateReason.None, CanPause = false }));
                deltas.Add(new ComposerChanged(_threads.StartedComposer));
                _timer.Dispose();
                _timer = null;
                finished = true;
            }

            if (deltas.Count > 0)
            {
                _threads.Publish(_thread, [.. deltas]);
                BatchesPublished++;
            }
        }

        if (finished)
        {
            Finished?.Invoke();
        }
    }
}
