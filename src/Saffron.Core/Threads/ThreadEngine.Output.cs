using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// An agent's declared output (feature 0008, section 3): a reply that does not return the JSON its file declares is asked
/// for once more in the same session, as a new step of the same turn; a second miss fails the thread.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>How many replies one step may give before it fails: the first and the one asked again.</summary>
    private const int MaxOutputAttempts = 2;

    private const string OutputInvalidCode = "output_invalid";

    /// <summary>A first miss with no session to ask again in (review 0001, 3b n6): the card does not say it was asked twice.</summary>
    private const string OutputInvalidNotAskedAgainCode = "output_invalid_not_asked_again";

    /// <summary>Saffron's fixed message asking again. The reasons name fields and types, never a returned value.</summary>
    internal static string AskAgainText(IReadOnlyList<string> problems) =>
        $"Your reply did not return the JSON your instructions declare. Problems: {string.Join(" ", problems)} Return it again; change nothing else.";

    /// <summary>
    /// Ends the step whose reply missed (<c>output_invalid</c>, with the reasons) and starts the next: Saffron's message,
    /// not drawn as the user's, and <c>step_started</c> with its attempt. The thread stays Working.
    /// </summary>
    /// <returns>The new step's ids.</returns>
    private async Task<(string StepExecutionId, RunId RunId)> AskAgainAsync(ThreadEntry entry, ActiveTurn turn, string stepExecutionId, IReadOnlyList<string> problems, int attempt)
    {
        string nextStep = Guid.CreateVersion7(time.GetUtcNow()).ToString("N");
        RunId runId = new(Guid.CreateVersion7(time.GetUtcNow()).ToString("N"));
        ValueTask written;
        Dictionary<string, KeptCommand> openCommands = KeepOpenCommands(entry);
        using (entry.Enter())
        {
            List<WriteOp> ops = [];
            if (entry.Live is not null)
            {
                ops.Add(CloseLive(entry, stepExecutionId, finalText: null, interrupted: false));
            }

            CloseOpenCalls(entry, stepExecutionId, ops, openCommands);
            StepFinishedPayload missed = WithStep(entry, new StepFinishedPayload(StepOutcomes.OutputInvalid, Problems: problems, SessionBegan: NeverBegan(turn))).WithDiff(turn.TakeGivenDiff());
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StepFinished, JsonSerializer.Serialize(missed, EventJson.Default.StepFinishedPayload), stepExecutionId)));
            entry.FinishedCalls = 0;
            entry.OpenCalls.Clear();
            entry.ReplyStarted = false;
            StoredEvent asked = NewEvent(
                entry, EventKinds.Message,
                JsonSerializer.Serialize(new MessagePayload(MessageRoles.User, AskAgainText(problems), Origin: MessageOrigins.AskedAgain), EventJson.Default.MessagePayload),
                stepExecutionId: null);
            ops.Add(new AppendEvent(asked));
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StepStarted, StepStartedJson(entry, runId, attempt), nextStep)));
            Post(entry, new ItemsAppended([new AskedAgainItem(asked.Seq, asked.At)]));
            OutputAskedAgain(logger, problems.Count, attempt);
            written = Queue(new WriteCommand(ops, Flush: true));
        }

        await written.ConfigureAwait(false);
        turn.SessionBegan = false;
        return (nextStep, runId);
    }

    /// <summary>The reasons the thread's last step kept, when its reply missed; null otherwise.</summary>
    private async Task<IReadOnlyList<string>?> LastProblemsAsync(string threadId, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> steps = await store.ReadEventsAsync(threadId, long.MaxValue, 1, [EventKinds.StepFinished], cancellationToken).ConfigureAwait(false);
        return steps.Count == 0 ? null : ReadPayload(steps[0].PayloadJson, EventJson.Default.StepFinishedPayload)?.Problems;
    }

    [LoggerMessage(EventId = 1096, Level = LogLevel.Information, Message = "The agent's reply did not return its declared output ({Problems} problems); asked again, attempt {Attempt}")]
    private static partial void OutputAskedAgain(ILogger logger, int problems, int attempt);
}
