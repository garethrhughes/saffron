using Saffron.Core.Threads;

namespace Saffron.Core.Commits;

/// <summary>
/// For each execution of a workflow's agent step, the one in which its session was last sent all the step is given (ADR 0065, point 4),
/// from the thread's <c>step_started</c> and <c>step_finished</c> in order. Anything not known has none: a false "not reviewed" is safe.
/// </summary>
/// <param name="freshSteps">The steps with <c>context: fresh</c>: one that begins drops its earlier session in the same write.</param>
internal sealed class SessionInputs(IReadOnlySet<string> freshSteps)
{
    // By step: the execution its session was last sent everything in; null when that is not known.
    private readonly Dictionary<string, string?> _whole = new(StringComparer.Ordinal);

    // By execution that was sent everything: its step, whether an earlier one's session may be there still, and that one's input.
    private readonly Dictionary<string, (string Step, bool Earlier, string? Before)> _starts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _inputOf = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _ends = new(StringComparer.Ordinal);
    private readonly List<string> _open = [];

    /// <summary>An execution has started and has no end: the store did not take it.</summary>
    public bool AnyOpen => _open.Count > 0;

    public void Started(string execution, StepStartedPayload started)
    {
        _open.Add(execution);
        if (started.Step is not string step)
        {
            return;
        }

        if (started is { Begins: true, Resumed: not true } || started.Resumed == false)
        {
            bool earlier = _whole.TryGetValue(step, out string? before);
            bool dropped = started.Begins == true && freshSteps.Contains(step);
            _starts[execution] = (step, earlier && !dropped, before);
            _whole[step] = execution;
        }
        else if (started.Begins == true || (started.Resumed != true && started.Attempt is null))
        {
            // It began with only words, which no path does; or an older build started it again, and did not record what it was sent.
            _whole[step] = null;
        }

        _inputOf[execution] = _whole.GetValueOrDefault(step);
    }

    /// <param name="execution">Null on the end written at a restart after a kill, which is the last started one's.</param>
    public void Finished(string? execution, long seq, StepFinishedPayload finished)
    {
        if (execution is null && _open.Count > 0)
        {
            execution = _open[^1];
        }

        if (execution is null)
        {
            return;
        }

        _open.Remove(execution);
        _ends[execution] = seq;
        if (_starts.TryGetValue(execution, out (string Step, bool Earlier, string? Before) start))
        {
            if (finished.SessionBegan == false)
            {
                // The session never had it: a later message to it goes on from what it had before.
                _whole[start.Step] = start.Before;
            }
            else if (finished is { SessionBegan: null, Outcome: not (StepOutcomes.Completed or StepOutcomes.OutputInvalid) } && start.Earlier)
            {
                // Not known, and the session may be an earlier round's. With none earlier there, one that is there began here.
                _whole[start.Step] = null;
            }
        }
    }

    public long? SeqOf(string execution) =>
        _inputOf.GetValueOrDefault(execution) is string input && _ends.TryGetValue(input, out long seq) ? seq : null;
}
