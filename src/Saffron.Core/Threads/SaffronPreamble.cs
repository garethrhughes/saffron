using System.Globalization;
using System.Text;

namespace Saffron.Core.Threads;

/// <summary>
/// Where a workflow step is, for Saffron's preamble (feature 0016, AC-14): its number in file order ("Step N"), how many steps
/// the workflow has, and whether a gate shows one of its fields.
/// </summary>
public sealed record PreambleStep(int Number, int Count, bool ShownAtGate);

/// <summary>
/// Saffron's fixed preamble on every agent turn (ADR 0058, point 11; feature 0016, AC-14): written here, never in an agent
/// file, so no agent can remove or change it. It comes first in the message a turn is sent, before what a step is given,
/// and the task stays last. Agent-facing wording, as 4a's data line is: never shown to the user, never stored by Saffron
/// (the runtime may keep the turns it is sent), never logged.
/// It describes Saffron's rules; the git guard and the command sandbox enforce them, and it promises nothing about either.
/// The only thing filled in is "step N of M".
/// </summary>
public static class SaffronPreamble
{
    public const string Heading = "## From Saffron";

    /// <summary>What ends the preamble and comes before the rest of the message: a Markdown thematic break.</summary>
    public const string Separator = "\n\n---\n\n";

    /// <summary>Every agent: Saffron owns git, and a command may be asked for or refused.</summary>
    public const string Git =
        "Saffron, the app running you, owns git here. Do not create a branch, commit, push or open a pull request, even where "
        + "other instructions say to: leave your changes in the working folder. Saffron commits them only after the user approves.";

    /// <summary>Every agent: what to do when a command is not run.</summary>
    public const string Commands =
        "Saffron may ask the user before a command runs, and a command may be refused. When one is refused, do not try to "
        + "reach the same end another way: say so in your reply.";

    /// <summary>A step a later gate shows (AC-14): its questions go in its returned fields.</summary>
    public const string AskInFields =
        "A sign-off later in the workflow shows the user what you return. Put any question for them in your returned fields.";

    private const string PartBreak = "\n\n";

    /// <summary>The preamble for a one-agent thread's turn (<paramref name="step"/> null) or a workflow step's.</summary>
    public static string For(PreambleStep? step)
    {
        StringBuilder text = new(Heading);
        text.Append(PartBreak).Append(Git);
        if (step is not null)
        {
            text.Append(PartBreak).Append(StepLine(step.Number, step.Count));
            if (step.ShownAtGate)
            {
                text.Append(' ').Append(AskInFields);
            }
        }

        return text.Append(PartBreak).Append(Commands).ToString();
    }

    /// <summary>The message a turn is sent: the preamble, the separator, then <paramref name="message"/> as it was.</summary>
    public static string Before(PreambleStep? step, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return For(step) + Separator + message;
    }

    private static string StepLine(int number, int count) =>
        string.Create(CultureInfo.InvariantCulture, $"You are step {number} of {count} of a workflow; other steps run before or after you, each on its own.")
        + " Work on the folder as it is now: earlier steps may have changed it. You cannot ask the user anything while this step runs.";
}
