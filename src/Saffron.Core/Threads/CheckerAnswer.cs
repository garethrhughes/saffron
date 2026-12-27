using System.Text;
using System.Text.Json;

namespace Saffron.Core.Threads;

/// <summary>What the checker says of one command (ADR 0086, point 3). The default is the user.</summary>
internal enum CheckerVerdict
{
    AskUser,
    Allow,
    Deny,
}

/// <summary>
/// Feature 0046, AC-8: the checker's whole reply, read strictly: one JSON object of at most <see cref="MostBytes"/> with exactly three keys in
/// this order, none twice: <c>does</c>, <c>answer</c> and <c>reason</c>. Anything else is <see cref="CheckerVerdict.AskUser"/>: the model works out the
/// effect first, so an answer that comes before it was given without. What the command does and the reason are a model's words: they are data, are drawn
/// as such, and are never logged.
/// </summary>
/// <param name="Reason">Its reason as it gave it; null when the reply couldn't be read.</param>
/// <param name="WasRead">False when the reply isn't one the instructions ask for: the card then says that the checker couldn't answer.</param>
internal sealed record CheckerAnswer(CheckerVerdict Verdict, string? Reason, bool WasRead)
{
    public const int MostBytes = 4 * 1024;

    /// <summary>Half as much again as the instructions ask for, since a model counts badly, and an answer that is out of form is the user's to give.</summary>
    public const int MostDoesCharacters = 600;

    public const int MostReasonCharacters = 200;

    /// <summary>
    /// What the command would really change, as the model worked it out before its answer; null when the reply couldn't be read. Only the live run's report
    /// has it: it isn't for the user, and isn't stored.
    /// </summary>
    public string? Does { get; init; }

    private static readonly CheckerAnswer Unread = new(CheckerVerdict.AskUser, null, WasRead: false);

    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow };

    public static CheckerAnswer Read(string? reply)
    {
        if (reply is null || reply.Length > MostBytes || Encoding.UTF8.GetByteCount(reply) > MostBytes)
        {
            return Unread;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(reply, Strict);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || document.RootElement.EnumerateObject().ToArray() is not [JsonProperty does, JsonProperty answer, JsonProperty reason]
                || !IsText(does, "does") || !IsText(answer, "answer") || !IsText(reason, "reason"))
            {
                return Unread;
            }

            CheckerVerdict? verdict = answer.Value.GetString() switch
            {
                "allow" => CheckerVerdict.Allow,
                "deny" => CheckerVerdict.Deny,
                "ask_user" => CheckerVerdict.AskUser,
                _ => null,
            };
            string effect = does.Value.GetString()!;
            string why = reason.Value.GetString()!;
            return verdict is not CheckerVerdict given || effect.Length > MostDoesCharacters || string.IsNullOrWhiteSpace(effect)
                || why.Length > MostReasonCharacters || string.IsNullOrWhiteSpace(why)
                ? Unread
                : new CheckerAnswer(given, why, WasRead: true) { Does = effect };
        }
        catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException or ArgumentException)
        {
            // Not JSON, a key twice, or half a surrogate pair in a string, as an escape or raw.
            return Unread;
        }
    }

    private static bool IsText(JsonProperty property, string name) => property.NameEquals(name) && property.Value.ValueKind == JsonValueKind.String;

    /// <summary>Its verdict alone: a log must never hold the model's words.</summary>
    public override string ToString() => $"{nameof(CheckerAnswer)} {Verdict}";
}
