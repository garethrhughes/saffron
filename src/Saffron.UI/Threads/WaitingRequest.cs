using System.Globalization;
using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>
/// What the bar of the whole window says of the request that waits (feature 0050, AC-6a; DQ-541; infosec's words): the card's own title and one line. The agent's reason, the
/// model's words and a server's description are never in it, and nothing of it is logged.
/// </summary>
/// <param name="RequestSeq">The engine's request, with <paramref name="IsApproval"/> what tells one request from the next: it is said once for each.</param>
/// <param name="Line">A command or a tool's name, on one line, hidden characters as codes, at most <see cref="MostCharacters"/>; or how many commands; empty for any other card.</param>
/// <param name="IsLiteral"><paramref name="Line"/> is drawn in Geist Mono.</param>
public sealed record WaitingRequest(long RequestSeq, bool IsApproval, string Title, string Line, bool IsLiteral)
{
    public const int MostCharacters = 200;

    /// <summary>Its name alone: a log or an exception must never hold a command.</summary>
    public override string ToString() => nameof(WaitingRequest);

    /// <summary>What a screen reader hears.</summary>
    public string Said => Line.Length == 0 ? Title : $"{Title}: {Line}";

    /// <summary>The approval goes before a workflow's question, as its card stands above it.</summary>
    internal static WaitingRequest? Of(ApprovalCardRow? approval, QuestionCardRow? question) => (approval, question) switch
    {
        ({ } card, _) => new(card.Card.RequestSeq, true, card.Title, LineOf(card.Card), IsLiteral: true),
        (null, GateCardRow { Card.Kind: GateCardKind.ProjectCommands } gate) => new(gate.RequestSeq, false, gate.Title, RunSentences.HowManyCommands(gate.Card.Commands.Count), IsLiteral: false),
        (null, { } card) => new(card.RequestSeq, false, card.Title, string.Empty, IsLiteral: false),
        _ => null,
    };

    private static string LineOf(ApprovalCard card) => card.Connection is { } ask ? OneLine(ask.Tool) : card.Kind == ToolKind.Command ? OneLine(card.Input) : string.Empty;

    /// <summary><paramref name="text"/> from its first character, what would break or hide in a line as codes, cut before it reaches a label. Reads no more of it than it shows.</summary>
    internal static string OneLine(string text)
    {
        StringBuilder line = new(MostCharacters + 1);
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                line.Append(CultureInfo.InvariantCulture, $"\\u{{{rune.Value:X}}}");
            }
            else
            {
                line.Append(rune);
            }

            if (line.Length > MostCharacters)
            {
                break;
            }
        }

        return CodedText.Cut(line.ToString(), MostCharacters);
    }
}
