namespace Saffron.Core.Commands;

/// <summary>
/// A running command's output for the screen (feature 0022, AC-1 and AC-2; ADR 0066, points 1 and 3): the last
/// <see cref="Characters"/> characters held in memory for this call only, cleaned (<see cref="OutputText"/>) and handed on
/// at most every <see cref="Interval"/>. Nothing of it is stored or logged; it is dropped when the call ends
/// (<see cref="Dispose"/>), after which nothing more is handed on. One reader appends; the clock's timer may hand on.
/// </summary>
public sealed class LiveOutput : IDisposable
{
    /// <summary>At most this often the screen is given the output.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    /// <summary>What is held: 64 Ki characters, as a run step's output.</summary>
    public const int Characters = OutputTail.RunStepCharacters;

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly Action<string, long> _publish;
    private readonly OutputTail _tail = new(Characters);
    private long _appended;
    private long? _lastPublished;
    private ITimer? _due;
    private bool _ended;

    /// <param name="publish">Given the cleaned text; called with this object's lock held, so calls never overlap or reorder.</param>
    public LiveOutput(TimeProvider time, Action<string> publish)
        : this(time, (text, _) => publish(text))
    {
        ArgumentNullException.ThrowIfNull(publish);
    }

    /// <param name="publish">
    /// Given the cleaned text and how many characters were written in all (re-check of 476eff0, n3); called with this
    /// object's lock held, so calls never overlap or reorder.
    /// </param>
    public LiveOutput(TimeProvider time, Action<string, long> publish)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(publish);
        _time = time;
        _publish = publish;
    }

    /// <summary>The output held now, cleaned.</summary>
    public string Text
    {
        get
        {
            lock (_gate)
            {
                return Cleaned();
            }
        }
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

            _tail.Append(chunk);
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
        _publish(Cleaned(), _appended);
    }

    /// <summary>The held text cleaned; once the start was let go, from the first whole line, so no cut sequence or half line shows.</summary>
    private string Cleaned()
    {
        string held = _tail.ToString();
        if (_appended > Characters)
        {
            int lineEnd = held.IndexOf('\n', StringComparison.Ordinal);
            held = lineEnd < 0 ? string.Empty : held[(lineEnd + 1)..];
        }

        return OutputText.Clean(held);
    }
}
