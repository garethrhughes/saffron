using Saffron.Contracts.Threads;
using Saffron.Core.Providers;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>Why a run ended before its calls did.</summary>
internal enum CheckerStop
{
    None,

    /// <summary>The provider said that the user's allowance is used up, and that it returns later than the run waits.</summary>
    AllowanceUsedUp,

    /// <summary>The provider refused the token: every other call would fail too.</summary>
    TokenRefused,

    /// <summary>No call had an answer, the run's pauses for it in between.</summary>
    Outage,

    /// <summary>The person stopped it.</summary>
    Interrupted,
}

/// <summary>
/// When a run's next call may start, and which may be asked again (feature 0046, AC-20). A busy service is given a pause; ten failures in a row are an
/// outage, which is given a longer one, and the calls it took were never put to a working service, so they lose none of their askings. The run ends
/// at a refused token, at a used-up allowance, and when an outage outlasts its pauses.
/// </summary>
internal sealed class CheckerPace(TimeProvider time, Func<TimeSpan, CancellationToken, Task> pause, CancellationToken cancellationToken)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, int> _askings = [];
    private readonly List<int> _inARow = [];
    private Task _hold = Task.CompletedTask;
    private int _outages;
    private int _pausesInOutage;

    public CheckerStop Stop { get; private set; }

    /// <summary>The code of the call that ended the run; null when none did.</summary>
    public string? StopCode { get; private set; }

    /// <summary>How often the run waited, and how long in all.</summary>
    public (int Times, TimeSpan InAll) Paused { get; private set; }

    /// <summary>Whether a call without an answer has an asking left.</summary>
    public bool MayAskAgain(int call)
    {
        lock (_gate)
        {
            return _askings.GetValueOrDefault(call) <= CheckerRun.Pauses.Count;
        }
    }

    /// <summary>
    /// Failures of an earlier pass are in no row with those to come: a few calls that always fail would make ten between them. An outage has ten calls or
    /// more to ask again, so it is still seen, and its pauses go on being counted.
    /// </summary>
    public void BeginPass()
    {
        lock (_gate)
        {
            _inARow.Clear();
        }
    }

    /// <summary>Waits out the pauses; null when no more calls may start, otherwise what <see cref="Came"/> wants back.</summary>
    public async Task<int?> MayStartAsync()
    {
        while (true)
        {
            Task hold;
            lock (_gate)
            {
                if (Stop != CheckerStop.None)
                {
                    return null;
                }

                if (_hold.IsCompletedSuccessfully)
                {
                    return _outages;
                }

                hold = _hold;
            }

            await hold.ConfigureAwait(false);
        }
    }

    public Task PauseAsync(TimeSpan wait) => PauseAsync(Task.CompletedTask, wait);

    /// <param name="call">Which of the run's calls it was.</param>
    /// <param name="started">What <see cref="MayStartAsync"/> gave it.</param>
    public void Came(int call, CheckerResult result, int started)
    {
        lock (_gate)
        {
            CheckReply reply = result.Reply;
            bool limited = reply.FailureKind == RunErrorKind.UsageLimit;
            TimeSpan wait = reply.AllowanceReturnsAt - time.GetUtcNow() ?? TimeSpan.Zero;
            if (reply.FailureKind is RunErrorKind.CredentialRejected or RunErrorKind.CredentialMissing || reply.FailureCode is "api_status_401" or "api_status_403")
            {
                End(CheckerStop.TokenRefused, reply);
                return;
            }

            if (limited && wait > CheckerRun.LongestWait)
            {
                End(CheckerStop.AllowanceUsedUp, reply);
                return;
            }

            if (result.Mark != CheckerMark.Failed)
            {
                _inARow.Clear();
                _pausesInOutage = 0;
            }
            else if (started < _outages)
            {
                // It was under way when the others failed: the same outage, already waited for.
                return;
            }
            else
            {
                _inARow.Add(call);
                _askings[call] = _askings.GetValueOrDefault(call) + 1;
                if (_inARow.Count >= CheckerRun.FailuresInAnOutage || _pausesInOutage > 0)
                {
                    _askings[call]--;
                }

                if (_inARow.Count >= CheckerRun.FailuresInAnOutage)
                {
                    Outage(reply, wait);
                    return;
                }
            }

            if ((limited || reply.FailureCode is "api_status_429" or "api_status_529") && _hold.IsCompleted)
            {
                _hold = PauseAsync(Task.CompletedTask, Longer(wait, CheckerRun.Pauses[0]));
            }
        }
    }

    private void Outage(CheckReply reply, TimeSpan wait)
    {
        if (_pausesInOutage == 0)
        {
            // The last was not counted; the ones before it were, not yet known to be of an outage.
            foreach (int lost in _inARow.SkipLast(1))
            {
                _askings[lost]--;
            }
        }

        _inARow.Clear();
        if (_pausesInOutage == CheckerRun.PausesInAnOutage)
        {
            End(CheckerStop.Outage, reply);
            return;
        }

        _pausesInOutage++;
        _outages++;
        _hold = PauseAsync(_hold, Longer(wait, CheckerRun.OutagePause));
    }

    private void End(CheckerStop stop, CheckReply reply)
    {
        if (Stop == CheckerStop.None)
        {
            (Stop, StopCode) = (stop, reply.FailureCode);
        }
    }

    private async Task PauseAsync(Task after, TimeSpan wait)
    {
        await after.ConfigureAwait(false);
        await pause(wait, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            Paused = (Paused.Times + 1, Paused.InAll + wait);
        }
    }

    private static TimeSpan Longer(TimeSpan one, TimeSpan other) => one > other ? one : other;
}
