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

    /// <summary>So many calls together had no answer that something is wrong.</summary>
    FailuresInARow,

    /// <summary>The person stopped it.</summary>
    Interrupted,
}

/// <summary>When a run's next call may start (feature 0046, AC-20): after a busy service's pause, and not at all once the run should end.</summary>
internal sealed class CheckerPace(TimeProvider time, Func<TimeSpan, CancellationToken, Task> pause, CancellationToken cancellationToken)
{
    private readonly Lock _gate = new();
    private Task _hold = Task.CompletedTask;
    private int _failuresInARow;

    public CheckerStop Stop { get; private set; }

    /// <summary>The code of the call that ended the run; null when none did.</summary>
    public string? StopCode { get; private set; }

    /// <summary>Waits out a pause; false when no more calls may start.</summary>
    public async Task<bool> MayStartAsync()
    {
        Task hold;
        lock (_gate)
        {
            hold = _hold;
        }

        await hold.ConfigureAwait(false);
        lock (_gate)
        {
            return Stop == CheckerStop.None;
        }
    }

    public void Came(CheckerResult result)
    {
        lock (_gate)
        {
            if (result.Mark != CheckerMark.Failed)
            {
                _failuresInARow = 0;
                return;
            }

            _failuresInARow++;
            CheckReply reply = result.Reply;
            bool limited = reply.FailureKind == RunErrorKind.UsageLimit;
            TimeSpan? wait = reply.AllowanceReturnsAt - time.GetUtcNow();
            CheckerStop stop = reply.FailureKind is RunErrorKind.CredentialRejected or RunErrorKind.CredentialMissing || reply.FailureCode is "api_status_401" or "api_status_403" ? CheckerStop.TokenRefused
                : limited && wait > CheckerRun.LongestWait ? CheckerStop.AllowanceUsedUp
                : _failuresInARow >= CheckerRun.MostFailuresInARow ? CheckerStop.FailuresInARow
                : CheckerStop.None;
            if (stop != CheckerStop.None)
            {
                (Stop, StopCode) = Stop == CheckerStop.None ? (stop, reply.FailureCode) : (Stop, StopCode);
            }
            else if ((limited || reply.FailureCode is "api_status_429" or "api_status_529") && _hold.IsCompleted)
            {
                _hold = pause(wait > CheckerRun.Pauses[0] ? wait.Value : CheckerRun.Pauses[0], cancellationToken);
            }
        }
    }
}
