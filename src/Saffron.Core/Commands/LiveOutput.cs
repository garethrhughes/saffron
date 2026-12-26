namespace Saffron.Core.Commands;

/// <summary>What the screen is given of a running command's output.</summary>
/// <param name="Appended">How many characters were written in all (feature 0022, re-check of 476eff0, n3).</param>
internal sealed record LiveText(OutputSnapshot Output, long Appended)
{
    public string Text { get; } = Output.ToText();

    /// <summary>Its name alone: a log or an exception must never hold the output.</summary>
    public override string ToString() => nameof(LiveText);
}

/// <summary>
/// A running command's output for the screen (feature 0022, AC-1 and AC-2; ADR 0066, points 1 and 3): the last
/// <see cref="Characters"/> characters held in memory for this call only, as whole lines ready to draw (<see cref="StyledOutput"/>), and handed on
/// at most every <see cref="Interval"/>. Nothing of it is stored or logged; it is dropped when the call ends
/// (<see cref="Dispose"/>), after which nothing more is handed on. One reader appends; the clock's timer may hand on.
/// </summary>
internal sealed class LiveOutput : IDisposable
{
    /// <summary>At most this often the screen is given the output.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    /// <summary>What is held: 64 Ki characters as they are shown, as many as a run step's output.</summary>
    public const int Characters = OutputTail.RunStepCharacters;

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly Action<LiveText> _publish;
    private readonly StyledOutput _output = new(Characters);
    private long _appended;
    private long? _lastPublished;
    private ITimer? _due;
    private bool _ended;

    /// <param name="publish">Called with this object's lock held, so calls never overlap or reorder.</param>
    public LiveOutput(TimeProvider time, Action<LiveText> publish)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(publish);
        _time = time;
        _publish = publish;
    }

    public void Append(string chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        lock (_gate)
        {
            if (_ended)
            {
                return;
            }

            _output.Append(chunk);
            _appended += chunk.Length;
            if (_due is not null)
            {
                return;
            }

            TimeSpan since = _lastPublished is long last ? _time.GetElapsedTime(last) : Interval;
            if (since >= Interval)
            {
                PublishLocked();
                return;
            }

            _due = _time.CreateTimer(_ => PublishDue(), null, Interval - since, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _ended = true;
            _due?.Dispose();
            _due = null;
        }
    }

    private void PublishDue()
    {
        lock (_gate)
        {
            _due?.Dispose();
            _due = null;
            if (!_ended)
            {
                PublishLocked();
            }
        }
    }

    private void PublishLocked()
    {
        _lastPublished = _time.GetTimestamp();
        _publish(new LiveText(_output.Read(complete: false), _appended));
    }
}
