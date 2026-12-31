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
            PermissionBy.Unasked => (true, AnswerGiver.Unasked),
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

        // Only what an answer that is listed needs is parsed: most calls of a thread are files read and written, with their contents.
        Dictionary<long, StoredEvent> before = [];
        List<AnsweredRequest> answers = [];
        foreach (StoredEvent stored in events)
        {
            if (stored.Kind is EventKinds.ToolCall or EventKinds.Request)
            {
                before[stored.Seq] = stored;
            }
            else if (stored is { Kind: EventKinds.Decision, RefSeq: long callSeq }
                && Read(stored, EventJson.Default.DecisionPayload) is { Outcome: ThreadEngine.Allow or ThreadEngine.Deny } decision
                && TryPlace(decision.By, out AnswerGiver? giver) && giver is AnswerGiver by)
            {
                ToolCallPayload? call = before.GetValueOrDefault(callSeq) is { Kind: EventKinds.ToolCall } called ? Read(called, EventJson.Default.ToolCallPayload) : null;

                // A request of another call's says nothing of this one.
                RequestPayload? request = decision.RequestSeq is long asked && before.GetValueOrDefault(asked) is { Kind: EventKinds.Request } question && question.RefSeq == callSeq
                    ? Read(question, EventJson.Default.RequestPayload)
                    : null;
                answers.Add(AnswerOf(stored.At, callSeq, by, decision, call, request));
            }
        }

        return answers;
    }

    private static AnsweredRequest AnswerOf(DateTimeOffset at, long callSeq, AnswerGiver by, DecisionPayload decision, ToolCallPayload? call, RequestPayload? request)
    {
        ToolKind kind = call is null ? ToolKind.Other : EventProjection.KindOf(call);
        string target = call?.Target ?? string.Empty;

        // An input in a blob isn't read for a list: the call's target stands for it, and its row has the rest.
        CommandRun? run = kind == ToolKind.Command ? CommandRuns.Asked(call!.Input, target, CommandActor.Agent, actorName: null, call.InputTruncated) : null;
        string shown = run?.Text ?? Text.ServerText.OnOneLine(target);
        bool allowed = decision.Outcome == ThreadEngine.Allow;
        bool isAgents = by == AnswerGiver.ApprovingAgent;

        // The model's words count only in its own decision, and only when that went the way they say.
        CheckedPayload? answer = isAgents && decision.Checker is CheckedPayload said && said.Allowed == allowed ? said : null;
        bool network = answer?.Network == true || decision.Network is not null || (isAgents && decision.Rule == PermissionRules.Network)
            || request is { Sites: not null } or { NoSites: not null } or { Rule: PermissionRules.Network };
        string? model = answer?.Model ?? request?.CheckerModel;
        string? named = CommandRules.ReasonForDisplay(model);
        return new AnsweredRequest(callSeq, at, kind, shown, allowed, by)
        {
            AskedIsWhole = run?.IsWhole == true,
            AskedHoldsCodes = run?.HoldsCodes ?? shown != target,
            CameToYou = request?.Checker is not null,
            Why = request?.Checker is string outcome ? CheckerOutcomes.CardReason(outcome) : null,
            Model = named,
            ModelNotNamed = model is not null && named is null,
            Reason = CommandRules.ReasonForDisplay(answer?.Reason ?? request?.CheckerReason),
            AskedForNetwork = network,
            Sites = network && request?.NoSites is null ? EventProjection.SitesOf(answer?.Sites ?? request?.Sites, run) : [],
            SitesNotRead = request?.NoSites == NoSitesCodes.NotRead,

            // The approving agent never opens the whole network, and the user's yes always does.
            Opened = !allowed ? NetworkOpened.Nothing
                : decision.Network == true ? NetworkOpened.Everything
                : isAgents && network ? NetworkOpened.Sites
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
