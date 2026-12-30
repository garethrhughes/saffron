using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;

namespace Saffron.Core.Threads;

/// <summary>How a request ended in a thread where the checker answers (feature 0046, AC-19): a closed set, for the log and the request's event. None says anything of the command.</summary>
internal static class CheckerOutcomes
{
    public const string Allowed = "allowed";
    public const string Refused = "refused";

    /// <summary>It refused a workflow's step, so the user is asked (AC-14).</summary>
    public const string RefusedStep = "refused_step";
    public const string LeftToUser = "left_to_user";

    // AC-10: no answer.
    public const string Unread = "unread";
    public const string Declined = "declined";
    public const string Failed = "failed";
    public const string TimedOut = "timed_out";
    public const string Blocked = "provider_blocked";

    // ADR 0086, point 11: the model.
    public const string NoModel = "no_model";
    public const string ConfirmModel = "confirm_model";
    public const string AnotherModel = "another_model";
    public const string UntestedModel = "untested_model";
    public const string FailedModel = "failed_model";

    // AC-15 and AC-16: it isn't asked.

    /// <summary>The user said no to this very command, or ran it without the network it asked for.</summary>
    public const string DeniedByUser = "denied_by_user";

    /// <summary>The user said no to a network request, or ran it without.</summary>
    public const string NetworkDeniedByUser = "network_denied_by_user";
    public const string RefusedInARow = "refused_in_a_row";
    public const string RefusedOften = "refused_often";
    public const string RefusedBefore = "refused_before";
    public const string NetworkRefusedBefore = "network_refused_before";
    public const string ManyAnswers = "many_answers";
    public const string ManyNetworkAllows = "many_network_allows";

    /// <summary>AC-6a: a run can't be given its own proxy here, so its sites can't be reached.</summary>
    public const string NoProxy = "no_proxy";

    // AC-3 and AC-12a: its answer is dropped.
    public const string SwitchedOff = "switched_off";
    public const string Changed = "changed";

    /// <summary>The turn was stopped, the thread is going or Saffron is closing.</summary>
    public const string Stopped = "stopped";

    /// <summary>The agent's runtime stopped waiting for its call.</summary>
    public const string GaveUp = "gave_up";

    // Feature 0056, AC-4: the user's while the switch is on, and the checker was never looked to. The card says nothing of it.

    /// <summary>A call of a connection's tool.</summary>
    public const string ConnectionCall = "connection_call";

    /// <summary>A check of several projects, or what is left of one (feature 0051, AC-13).</summary>
    public const string SeveralProjects = "several_projects";

    /// <summary>Any other: no command, or the switch was turned on as it was being asked.</summary>
    public const string NotLookedTo = "not_looked_to";

    private const string RoutePrefix = "user_";

    /// <summary>It was the user's from the start (<see cref="ApprovalRouting"/>).</summary>
    public static string Of(UserAskReason reason) => RoutePrefix + JsonNamingPolicy.SnakeCaseLower.ConvertName(reason.ToString());

    /// <summary>What the card says of <paramref name="outcome"/>; null when it says nothing, as for a request that was never the checker's.</summary>
    public static CheckerCardReason? CardReason(string outcome) => outcome switch
    {
        LeftToUser => CheckerCardReason.LeftToYou,
        RefusedStep => CheckerCardReason.RefusedStep,
        Unread or Failed or TimedOut or Blocked => CheckerCardReason.CouldNotAnswer,
        Declined => CheckerCardReason.Declined,
        NoModel => CheckerCardReason.NoModel,
        ConfirmModel or AnotherModel => CheckerCardReason.ConfirmModel,
        UntestedModel => CheckerCardReason.ModelNotKnown,
        FailedModel => CheckerCardReason.ModelFailed,
        RefusedInARow or RefusedOften => CheckerCardReason.RefusedOften,
        RefusedBefore or NetworkRefusedBefore => CheckerCardReason.RefusedBefore,
        ManyAnswers or ManyNetworkAllows => CheckerCardReason.AnsweredMany,
        NoProxy => CheckerCardReason.NoProxy,
        DeniedByUser => CheckerCardReason.YouRefused,
        NetworkDeniedByUser => CheckerCardReason.YouRefusedNetwork,
        _ => null,
    };
}
