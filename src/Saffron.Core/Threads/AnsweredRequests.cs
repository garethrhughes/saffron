using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>Feature 0056, AC-4: every request of a thread that was answered, read from its stored events alone, so a restart changes nothing. Nothing of it is logged.</summary>
internal static class AnsweredRequests
{
    /// <summary>The kinds it is read from.</summary>
    public static readonly IReadOnlyList<string> Kinds = [EventKinds.ToolCall, EventKinds.Request, EventKinds.Decision];

    /// <summary>Whose answer a decision is, each value of <see cref="PermissionBy"/> placed by hand.</summary>
    /// <param name="giver">Null when it is nobody's: a rule of Saffron's own, or an end that came before any answer.</param>
    /// <returns>False for a value nobody has placed.</returns>
    public static bool TryPlace(string by, out AnswerGiver? giver)
    {
        (bool isPlaced, giver) = by switch
        {
            PermissionBy.Checker => (true, AnswerGiver.ApprovingAgent),
            PermissionBy.User => (true, AnswerGiver.You),
            PermissionBy.ThreadRule => (true, AnswerGiver.ThreadRule),
            PermissionBy.ThreadAllowance => (true, AnswerGiver.ThreadAllowance),
            PermissionBy.ConnectionSwitch => (true, AnswerGiver.ConnectionSwitch),
            PermissionBy.Fixed or PermissionBy.Stopped or PermissionBy.Expired or PermissionBy.AppClosed => (true, null),
            _ => (false, (AnswerGiver?)null),
        };
        return isPlaced;
    }

    /// <param name="events">The thread's events of <see cref="Kinds"/>, oldest first.</param>
    public static IReadOnlyList<AnsweredRequest> Of(IEnumerable<StoredEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        Dictionary<long, ToolCallPayload> calls = [];
        Dictionary<long, RequestPayload> requests = [];
        List<AnsweredRequest> answers = [];
        foreach (StoredEvent stored in events)
        {
            switch (stored.Kind)
            {
                case EventKinds.ToolCall when Read(stored, EventJson.Default.ToolCallPayload) is ToolCallPayload call:
                    calls[stored.Seq] = call;
                    break;
                case EventKinds.Request when Read(stored, EventJson.Default.RequestPayload) is RequestPayload request:
                    requests[stored.Seq] = request;
                    break;
                case EventKinds.Decision when stored.RefSeq is long callSeq
                    && Read(stored, EventJson.Default.DecisionPayload) is { Kind: null } decision
                    && TryPlace(decision.By, out AnswerGiver? giver) && giver is AnswerGiver by:
                    answers.Add(AnswerOf(stored.At, callSeq, by, decision, calls.GetValueOrDefault(callSeq), decision.RequestSeq is long asked ? requests.GetValueOrDefault(asked) : null));
                    break;
            }
        }

        return answers;
    }

    private static AnsweredRequest AnswerOf(DateTimeOffset at, long callSeq, AnswerGiver by, DecisionPayload decision, ToolCallPayload? call, RequestPayload? request)
    {
        ToolKind kind = call is null ? ToolKind.Other : EventProjection.KindOf(call);

        // An input in a blob isn't read for a list: the call's target stands for it, and its row has the rest.
        CommandRun? run = kind == ToolKind.Command ? CommandRuns.Asked(call!.Input, call.Target, CommandActor.Agent, actorName: null, call.InputTruncated) : null;
        bool allowed = decision.Outcome == ThreadEngine.Allow;
        CheckedPayload? answer = decision.Checker;
        bool network = answer?.Network == true || decision.Network is not null || request?.Sites is not null || request?.Rule == PermissionRules.Network;
        IReadOnlyList<string> sites = network ? EventProjection.SitesOf(answer?.Sites ?? request?.Sites, run) : [];
        string? model = answer?.Model ?? request?.CheckerModel;
        return new AnsweredRequest(callSeq, at, kind, run?.Text ?? Text.ServerText.OnOneLine(call?.Target ?? string.Empty), allowed, by)
        {
            AskedIsWhole = run?.IsWhole == true,
            AskedHoldsCodes = run?.HoldsCodes == true,
            CameToYou = request?.Checker is not null,
            Why = request?.Checker is string outcome ? CheckerOutcomes.CardReason(outcome) : null,
            Model = string.IsNullOrEmpty(model) ? null : model,
            ModelNotNamed = model?.Length == 0,
            Reason = answer?.Reason ?? request?.CheckerReason,
            AskedForNetwork = network,
            Sites = sites,

            // The approving agent never opens the whole network, and the user's yes always does.
            Opened = !allowed ? NetworkOpened.Nothing
                : decision.Network == true ? NetworkOpened.Everything
                : answer?.Network == true ? NetworkOpened.Sites
                : NetworkOpened.Nothing,
        };
    }

    private static T? Read<T>(StoredEvent stored, JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(stored.PayloadJson, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
