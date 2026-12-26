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
/// Feature 0046, AC-8: the checker's whole reply, read strictly: one JSON object of at most <see cref="MostBytes"/> with exactly two keys,
/// neither twice, <c>answer</c> and <c>reason</c>. Anything else is <see cref="CheckerVerdict.AskUser"/>. The reason is a model's words:
/// it is data, is drawn as such, and is never logged.
/// </summary>
/// <param name="Reason">Its reason as it gave it; null when the reply couldn't be read.</param>
/// <param name="WasRead">False when the reply isn't one the instructions ask for: the card then says that the checker couldn't answer.</param>
internal sealed record CheckerAnswer(CheckerVerdict Verdict, string? Reason, bool WasRead)
{
    public const int MostBytes = 4 * 1024;

    public const int MostReasonCharacters = 200;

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
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 2
                || !root.TryGetProperty("answer", out JsonElement answer) || answer.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("reason", out JsonElement reason) || reason.ValueKind != JsonValueKind.String)
            {
                return Unread;
            }

            CheckerVerdict? verdict = answer.GetString() switch
            {
                "allow" => CheckerVerdict.Allow,
                "deny" => CheckerVerdict.Deny,
                "ask_user" => CheckerVerdict.AskUser,
                _ => null,
            };
            string why = reason.GetString()!;
            return verdict is not CheckerVerdict given || why.Length > MostReasonCharacters || string.IsNullOrWhiteSpace(why)
                ? Unread
                : new CheckerAnswer(given, why, WasRead: true);
        }
        catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException or ArgumentException)
        {
            // Not JSON, a key twice, or half a surrogate pair in a string, as an escape or raw.
            return Unread;
        }
    }

    /// <summary>Its verdict alone: a log must never hold the reason.</summary>
    public override string ToString() => $"{nameof(CheckerAnswer)} {Verdict}";
}
