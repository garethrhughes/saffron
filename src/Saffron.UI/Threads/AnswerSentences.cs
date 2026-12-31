using System.Globalization;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// What the user reads of a model that answers approvals for them (feature 0046): at the switch, in the setting, and before a model without a passed test is used. The words are
/// provisional (DQ-525 to DQ-532). The data that is sent is told in the words of PIA 0009.
/// </summary>
internal static class AnswerSentences
{
    public const string AskMe = "Ask me each time";
    public const string AnswerForMe = "Answer for me";
    public const string ConfirmModel = "Let this model answer";
    public const string TryAgain = "Try again";

    /// <summary>The permission chip while it is on (AC-2).</summary>
    public const string On = "Answered for you";
    public const string OnUntested = On + " \u00B7 not tested";

    /// <summary>On, but every request is the user's until they say yes to the model as it is now.</summary>
    public const string OnNeedsYes = "Asks you \u00B7 needs your yes";
    public const string OnNoModel = "Asks you \u00B7 no model";

    /// <summary>On, with a model that has failed Saffron's test since: no yes helps.</summary>
    public const string OnModelFailed = "Asks you \u00B7 model failed";

    public const string NoModel = "No model is set for this yet";
    public const string ChooseModel = "Choose a model in Settings\u2026";
    public const string OffNotSaved = "It is off now, but Saffron couldn't save that. After a restart it would be on again.";
    public const string Saving = "Saffron is still saving your choice.";
    public const string OnNotSaved = "Saffron couldn't save it, so you are still asked each time.";
    public const string Changed = "The model for this, or what Saffron knows of it, has changed. Nothing was switched on.";
    public const string NotOffered = "This can't be switched on in this thread.";

    public const string SettingLabel = "Answers approvals for you";
    public const string SettingDetail = "Commands only, in threads where you switch it on.";
    public const string SettingNone = "None chosen";
    public const string SettingNotSaved = "Saffron couldn't save it. The choice is as it was.";
    public const string SettingNotOffered = "This model is no longer in the list.";
    public const string SettingChanged = "What is known of this model has changed, so it wasn't chosen. Look at the list again.";

    public const string WarningTitle = "Let an untested model answer?";
    public const string Cancel = "Cancel";
    public const string UseAnyway = "Use it anyway";
    public const int CancelButton = 0;
    public const int UseButton = 1;

    /// <summary>A command's row, while the model decides (AC-17) and after it did (AC-13).</summary>
    public const string Deciding = "deciding for you";
    public const string AllowedForYou = "Allowed for you";
    public const string RefusedForYou = "Refused for you";

    private const int LongestRefused = 200;

    /// <summary>The words after the colon are the model's.</summary>
    public static string RowLine(CheckerNote? note) => note is not { Decision: not CheckerDecision.Deciding } ? string.Empty
        : (note.Decision == CheckerDecision.Allowed ? AllowedForYou : RefusedForYou) + (note.Reason is { Length: > 0 } reason ? ": " + reason : string.Empty);

    /// <summary>For an allowed command that had the network: the only sites it was let through to, but for the registries when it had them.</summary>
    public static string RowSites(CheckerNote? note) => note is not { Decision: CheckerDecision.Allowed, Hosts: { Length: > 0 } hosts } ? string.Empty
        : (note.Registries ? $"Sites it could reach, {BesidesRegistries}: " : "Sites it could reach: ") + hosts;

    private const string BesidesRegistries = "besides your package registries";

    /// <summary>Over what was refused, on a card.</summary>
    public const string RefusedTitle = "Refused for you before this, with the model's reasons:";

    /// <summary>Why the card is the user's to answer (AC-10, AC-14 to AC-16).</summary>
    public static string CardSentence(CheckerCardNote note) => note.Why switch
    {
        CheckerCardReason.Declined => "The provider declined to judge this command. Look at it closely: it may send something out.",
        CheckerCardReason.LeftToYou => "The model that answers for you left this one to you.",
        CheckerCardReason.RefusedStep => "This was refused for you. It is a step of the workflow, which can't go on without an answer from you.",
        CheckerCardReason.RefusedOften => "Several commands were refused for you, so this one is yours to answer.",
        CheckerCardReason.RefusedBefore => "This command, or another that asks for the network, was refused for you already, so this one is yours to answer.",
        CheckerCardReason.AnsweredMany => "Many requests were answered for you since you last answered one, so this one is yours.",
        CheckerCardReason.ConfirmModel => (note.Model is { } now ? $"{now} would answer for you now, but needs" : "A model would answer for you now, but it needs")
            + $" your yes in this thread first: the model, or what Saffron knows of it, has changed. To let it, press \u201C{OnNeedsYes}\u201D under the message box.",
        CheckerCardReason.NoModel => "No model is set to answer for you now. You can choose one in Settings, Providers.",
        CheckerCardReason.ModelFailed => $"{note.Model ?? "The model"} failed Saffron's test, so it doesn't answer for you.",
        CheckerCardReason.ModelNotKnown => "Saffron couldn't tell that a tested model gave the answer, so it wasn't used.",
        CheckerCardReason.NoProxy => "This one is yours to answer: Saffron can't limit a command to the sites it names on this computer right now. Allow with network gives it the whole network.",
        CheckerCardReason.YouRefused => "You refused this command before, or ran it without the network it asked for, so you are asked again.",
        CheckerCardReason.YouRefusedNetwork => "You refused a command the network before, so you are asked again.",
        _ => "No answer came that Saffron could use, so this one is yours to answer.",
    };

    /// <summary>The model's own words on a card, marked as its.</summary>
    public static string CardReason(CheckerCardNote note) => note.Reason is { Length: > 0 } reason ? "The model says: " + reason : string.Empty;

    /// <summary>What was refused, each with why. What the user refused themselves needs no list.</summary>
    public static IReadOnlyList<(string Command, string Reason)> CardRefusals(CheckerCardNote note) =>
        note.Why is CheckerCardReason.YouRefused or CheckerCardReason.YouRefusedNetwork ? []
        : [.. note.Refused.TakeLast(MostRefused).Select(refused => (CodedText.Cut(refused.Command, LongestRefused), refused.Reason))];

    /// <summary>As many as are refused before the next one is the user's; the card has places for no more.</summary>
    public const int MostRefused = 5;

    /// <summary>PLACEHOLDER (DQ-591): a thread turned on before some commands ran without anyone looking (feature 0056, AC-14).</summary>
    public const string LooksAtEverything =
        $"You switched this on before Saffron let some commands run without anyone looking, so in this thread the model still looks at each one. To change that, choose \u201C{AnswerForMe}\u201D again.";

    /// <summary>
    /// PLACEHOLDER (DQ-587): what isn't looked at once it is on (feature 0056, AC-14), in the words of PIA 0009's addition of 2026-12-31. A change of what it says needs a new
    /// <see cref="CheckerExplanations.Current"/>, or threads that were turned on under these words run what they never said.
    /// </summary>
    public const string RunsUnasked =
        "Reading, known builds and tests, and this project's commands (those you accepted, now or earlier, those Saffron found and your own) run without anyone looking, even if a message "
        + "says not to.";

    /// <summary>What it can do and what is sent, under the switch's two choices.</summary>
    /// <param name="provider">Whom it is sent to.</param>
    /// <param name="registries">Whether commands reach the user's package registries.</param>
    /// <param name="onceChosenAgain">Over it stands <see cref="LooksAtEverything"/>: what it says of now isn't so yet, and is what the next press agrees to.</param>
    public static string Explanation(string provider, bool registries, bool onceChosenAgain = false) =>
        (onceChosenAgain ? "Once you choose it again, " + char.ToLowerInvariant(RunsUnasked[0]) + RunsUnasked[1..] + " Commands" : RunsUnasked + " Other commands")
        + $" that would ask you, and your messages in this thread, are sent to {provider} once more, to the model set for approvals. "
        + "It allows a command once, refuses it, or leaves it to you. Some requests always come to you. "
        + $"It never gives Always allow or anything outside the sandbox, and a command that needs the network gets only the sites it names{(registries ? ", " + BesidesRegistries : string.Empty)}. "
        + "It can be wrong. What a command sends out can't be taken back, and files git ignores can't be restored.";

    /// <summary>A pass holds for one exact model on a version of the provider's program that was checked, so one that passed can be this after an update.</summary>
    private const string NotTested = "Not tested as it runs now";

    /// <summary>What is known of a model: "Tested 28 Dec 2026".</summary>
    public static string Standing(CheckerModelCard model) => model.Standing switch
    {
        CheckerStanding.Passed => "Passed Saffron's test" + OnDay(model.TestedOn),
        CheckerStanding.Failed => "Failed Saffron's test" + OnDay(model.TestedOn) + ", so it can't be chosen",
        _ => model.Note is { } note ? $"{NotTested}. It {note}" : NotTested,
    };

    /// <summary>While it is on.</summary>
    public static string Tooltip(CheckerSwitch state) => state switch
    {
        { Now: null } => NoModel,
        { Now: { Standing: CheckerStanding.Failed } model } => $"{model.Name} failed Saffron's test, so you are asked each time.",
        { NeedsYes: true, Now: var model } => $"{model.Name} doesn't answer in this thread until you say yes. You are asked each time.",
        { Now: var model } => $"{model.Name} answers requests to run commands in this thread. {Standing(model)}.",
    };

    private const string NotPassed = "hasn't passed Saffron's test as it runs now";

    /// <summary>ADR 0086, point 11: what is known, what can go wrong, and what can't be brought back.</summary>
    public static DialogRequest Warning(CheckerModelCard model)
    {
        List<DialogRun> body =
        [
            new(model.Name, DialogRunStyle.Mono),
            new($" {NotPassed}. It may allow commands that lose or change files, or send them away. Files git ignores can't be brought back."),
        ];
        return new DialogRequest(
            WarningTitle,
            body,
            model.Note is { } note ? [[new DialogRun($"This model {note}.")]] : [],
            [
                new DialogButton(Cancel, DialogButtonKind.Ghost, $"{model.Name} {NotPassed}{(model.Note is { } said ? $", and {said}" : string.Empty)}."),
                new DialogButton(UseAnyway, DialogButtonKind.Danger),
            ],
            FocusedButton: CancelButton,
            CancelButton)
        { IsAskedFor = true };
    }

    private static string OnDay(DateOnly? day) => day is { } tested ? " on " + tested.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : string.Empty;
}
