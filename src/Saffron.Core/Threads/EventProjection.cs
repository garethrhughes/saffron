using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>
/// The thread view and the event log panel are both read from the events (feature brief 0001, section 3.2).
/// The log's rows carry sizes and names, never message text (section 6.4).
/// </summary>
public static class EventProjection
{
    /// <summary>How much of a snapshot's commit id the event log shows (feature 0005, section 7.2).</summary>
    private const int ShownCommitLength = 12;

    /// <summary>How much of a commit's id its row in the thread shows, as git's short form (feature 0020, AC-7).</summary>
    private const int CommitRowLength = 7;

    /// <summary>The most items of one returned list the thread draws.</summary>
    public const int MaxShownLines = 50;

    /// <summary>The most lines of one returned text the thread draws; a run step's output keeps its last <see cref="MaxShownLines"/>.</summary>
    public const int MaxTextLines = 400;

    /// <summary>
    /// The most lines of the returned JSON (the declared output the agent returned, written again indented; not the reply's
    /// own text) the returned block's { } JSON view draws (as L-3: a long one cannot hold up the window).
    /// </summary>
    public const int MaxJsonLines = 400;

    /// <summary>
    /// The most characters of the returned JSON the { } JSON view draws, 64 KiB: returned JSON of few but very long lines cannot
    /// hold up the window either (infosec review of the third round, I-2).
    /// </summary>
    public const int MaxJsonCharacters = 64 * 1024;

    /// <summary>A nested field's type is kept under <c>parent.child</c>; a field name never holds a dot.</summary>
    public const char NestedSeparator = '.';

    /// <summary>
    /// The { } JSON view's writer. Its text is only ever drawn in a native label, never put in HTML or a script, so an
    /// apostrophe, <c>&lt;</c>, <c>&amp;</c> and an accented letter are written as themselves rather than as escapes (slice 3's
    /// code review, 2026-12-07 design answers, M-1). This encoder leaves some characters that hide or turn text around
    /// unescaped (U+202E, a zero-width space), so <see cref="IndentedOf"/> draws each as U+FFFD, as the rows do (infosec L-4).
    /// </summary>
    private static readonly JsonWriterOptions IndentedJson = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The <c>one_of</c> values Saffron knows the meaning of (DQ-86). Any other is plain.</summary>
    private static readonly Dictionary<string, ReturnedMeaning> KnownMeanings = new(StringComparer.Ordinal)
    {
        ["approved"] = ReturnedMeaning.Ok,
        ["done"] = ReturnedMeaning.Ok,
        ["passed"] = ReturnedMeaning.Ok,
        ["changes_requested"] = ReturnedMeaning.Danger,
        ["failed"] = ReturnedMeaning.Danger,
        ["needs_info"] = ReturnedMeaning.NeedsYou,
        ["needs_input"] = ReturnedMeaning.NeedsYou,
        ["needs_you"] = ReturnedMeaning.NeedsYou,
    };

    /// <summary>What a <c>one_of</c> value means to Saffron (DQ-86), as the returned block draws it: Plain for any value it does not know.</summary>
    internal static ReturnedMeaning MeaningOf(string value) => KnownMeanings.GetValueOrDefault(value, ReturnedMeaning.Plain);

    /// <summary>The row the thread view draws for an event, or null for a kind it does not draw.</summary>
    public static ThreadItem? ToItem(StoredEvent stored) => Read(stored, ReplyReader.Quiet);

    private static ThreadItem? Read(StoredEvent stored, ReplyReader replies)
    {
        ArgumentNullException.ThrowIfNull(stored);
        try
        {
            switch (stored.Kind)
            {
                case EventKinds.Message:
                    MessagePayload message = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.MessagePayload)!;
                    return message.Role == MessageRoles.User
                        ? UserItem(stored, message)
                        : new AgentMessageItem(stored.Seq, replies.ParseMessage(message.Text), IsStreaming: false, WasInterrupted: message.Interrupted == true, message.Model);
                case EventKinds.Error:
                    ErrorPayload error = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ErrorPayload)!;
                    return new RunErrorItem(
                        stored.Seq, RunErrorNames.Parse(error.Kind), error.Retryable,
                        error.RetryAfter is long at ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null);
                case EventKinds.ToolCall:
                    ToolCallPayload call = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ToolCallPayload)!;
                    return new ToolCallItem(stored.Seq, Text.ServerText.ToolName(call.Tool), KindOf(call), Text.ServerText.OnOneLine(call.Target), ToolCallStatus.Running, Tail: null)
                    {
                        // Feature 0034, AC-9: a run step's project command's source, as its call recorded it.
                        CommandOrigin = Projects.ProjectCommandSets.OriginNamed(call.Source),
                        CommandName = call.Name,
                        Search = SearchOf(call),

                        // Feature 0044: who ran it is its step's to say, and an input in a blob is read by the engine.
                        Run = KindOf(call) == ToolKind.Command ? CommandRuns.Asked(call.Input, call.Target, CommandActor.Agent, actorName: null, call.InputTruncated) : null,
                    };
                case EventKinds.StepFinished:
                    return ReturnedOf(stored.Seq, JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StepFinishedPayload)!);
                case EventKinds.Snapshot:
                    return NotRecordedOf(stored);
                case EventKinds.CommitMade:
                    return CommitOf(stored.Seq, JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.CommitMadePayload)!, stored.At);
                case EventKinds.BranchPushed:
                    return PushOf(stored.Seq, JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.BranchPushedPayload)!, stored.At);
                case EventKinds.PullRequestOpened:
                    return PullRequestOf(stored.Seq, JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.PullRequestOpenedPayload)!, stored.At);
                case EventKinds.ConnectionLeftOut:
                    ConnectionLeftOutPayload left = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ConnectionLeftOutPayload)!;
                    Connections.ConnectionLeftOut without = Connections.ConnectionLeftOut.Of(left);
                    return new ConnectionLeftOutItem(stored.Seq, without.Sentence(left.Project), stored.At)
                    {
                        Connection = without.Connection,
                        FileOf = without.FileOf,
                        IsSomeTools = without.Code == Connections.ConnectionLeftOut.SomeTools,
                    };
                case EventKinds.WorktreeRemovedAfterMerge:
                    return new MergeOutcomeItem(
                        stored.Seq, Contracts.Commits.MergeWatchStatus.Removed, JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.WorktreeRemovedPayload)!.BranchDeleted, stored.At);
                case EventKinds.WorktreeKept:
                    return new MergeOutcomeItem(
                        stored.Seq, KeptStatusOf(JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.WorktreeKeptPayload)!.Reason), BranchDeleted: false, stored.At);
                default:
                    return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A typed message, or a Retry's divider with its time and the user's note alone (DQ-33). A Retry written before the
    /// note was kept on its own sent the fixed text when there was no note.
    /// </summary>
    private static ThreadItem UserItem(StoredEvent stored, MessagePayload message)
    {
        if (message.Origin == MessageOrigins.AskedAgain)
        {
            return new AskedAgainItem(stored.Seq, stored.At);
        }

        if (message.Origin != MessageOrigins.Retry)
        {
            return UserItem(stored.Seq, message.Said(), retriedAt: null);
        }

        string note = message.Note ?? (message.Text == ThreadEngine.RetryText ? string.Empty : message.Text);
        return UserItem(stored.Seq, UserWords.Read(note, message.Attachments), stored.At);
    }

    /// <summary>
    /// What the user said, as the thread shows it; <paramref name="retriedAt"/> is a Retry's time. A pasted message can hold characters no one sees, or that turn the text around them:
    /// drawn and copied as a reply's are (feature 0048, AC-4). Its event, and what an agent is sent, have it as it was written.
    /// </summary>
    internal static UserMessageItem UserItem(long seq, UserWords said, DateTimeOffset? retriedAt) =>
        new(seq, Text.BlockParser.Source(said.Words), IsRetry: retriedAt is not null, retriedAt) { Attachments = said.Shown() };

    /// <summary>A commit's row (feature 0020, AC-7): its short id, the message's first line and the branch, as the event holds them.</summary>
    public static CommitItem CommitOf(long seq, CommitMadePayload payload, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(payload);
        string shortCommit = payload.Commit.Length <= CommitRowLength ? payload.Commit : payload.Commit[..CommitRowLength];
        // The branch and the message are the repository's and the user's: drawn with each hidden character as U+FFFD (infosec, L-3).
        return new CommitItem(
            seq, shortCommit, HiddenCharacters.Replace(payload.Message.Split('\n', 2)[0]), HiddenCharacters.Replace(payload.Branch),
            payload.WithoutReview == true, payload.ChangedByHooks == true, at)
        {
            Steps = [.. (payload.Steps ?? []).Select(step => new StepRan(HiddenCharacters.Replace(step.Name), step.Status))],
            WithoutHooks = payload.WithoutHooks == true,
        };
    }

    /// <summary>A push's row (feature 0035, AC-11): the remote's name, the branch and its destination, as the event holds them.</summary>
    public static PushItem PushOf(long seq, BranchPushedPayload payload, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(payload);
        string shortCommit = payload.Commit.Length <= CommitRowLength ? payload.Commit : payload.Commit[..CommitRowLength];
        // The names are the repository's: drawn with each hidden character as U+FFFD, as a commit's branch is.
        return new PushItem(
            seq, HiddenCharacters.Replace(payload.Remote), HiddenCharacters.Replace(payload.Branch), HiddenCharacters.Replace(payload.Destination), shortCommit,
            payload.HooksRan, payload.SetUpstream, at)
        {
            WithoutHooks = payload.WithoutHooks == true,
        };
    }

    /// <summary>A pull request's row (feature 0036, AC-8; DQ-255): its host and number, as the event holds them.</summary>
    public static PullRequestItem PullRequestOf(long seq, PullRequestOpenedPayload payload, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return new PullRequestItem(seq, payload.Number, HiddenCharacters.Replace(payload.Host), payload.Draft, payload.AlreadyOpen, at);
    }

    /// <summary>The merge watch's line for a <c>worktree_kept</c> reason (feature 0036, AC-12); an unknown one reads as a removal that failed.</summary>
    public static Contracts.Commits.MergeWatchStatus KeptStatusOf(string reason) => reason switch
    {
        WorktreeKeptReasons.BranchMoved => Contracts.Commits.MergeWatchStatus.KeptBranchMoved,
        WorktreeKeptReasons.WorkTreeChanged => Contracts.Commits.MergeWatchStatus.KeptWorkTreeChanged,
        WorktreeKeptReasons.ClosedUnmerged => Contracts.Commits.MergeWatchStatus.KeptClosedUnmerged,
        WorktreeKeptReasons.WatchExpired => Contracts.Commits.MergeWatchStatus.KeptWatchExpired,
        WorktreeKeptReasons.HooksReachTree => Contracts.Commits.MergeWatchStatus.KeptHooksReachTree,
        WorktreeKeptReasons.FiltersReachTree => Contracts.Commits.MergeWatchStatus.KeptFiltersReachTree,
        WorktreeKeptReasons.SettingsInProject => Contracts.Commits.MergeWatchStatus.KeptSettingsInProject,
        WorktreeKeptReasons.HeadElsewhere => Contracts.Commits.MergeWatchStatus.KeptHeadElsewhere,
        _ => Contracts.Commits.MergeWatchStatus.KeptRemovalFailed,
    };

    /// <summary>
    /// DQ-75: a turn's end whose snapshot failed is a divider in the transcript; any other snapshot draws nothing. A failed
    /// baseline or before-turn snapshot is not: the turn's end records its changes with the gap.
    /// </summary>
    public static ChangesNotRecordedItem? NotRecordedOf(StoredEvent stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        SnapshotPayload payload = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.SnapshotPayload)!;
        return payload is { Kind: SnapshotKinds.AfterTurn, Outcome: SnapshotOutcomes.Failed } ? new ChangesNotRecordedItem(stored.Seq, stored.At) : null;
    }

    /// <summary>
    /// The returned block of a completed agent step (feature 0008, section 6), or null for a step that returned nothing:
    /// the assistant's, a failed or stopped one. Each declared field in declaration order, drawn as its declared type; a
    /// declared field the reply left out is "Not returned" in its place (DQ-86). A field with no declared type follows.
    /// </summary>
    public static ReturnedItem? ReturnedOf(long seq, StepFinishedPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Output is not { ValueKind: JsonValueKind.Object } output)
        {
            return null;
        }

        IReadOnlyDictionary<string, string> types = payload.Types ?? new Dictionary<string, string>(StringComparer.Ordinal);
        bool runStep = IsRunStep(types);
        List<ReturnedField> fields = [];
        foreach ((string name, string type) in types.Where(pair => !pair.Key.Contains(NestedSeparator, StringComparison.Ordinal)))
        {
            fields.Add(output.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null
                ? FieldOf(name, type, value, types, runOutput: runStep && name == Workflows.RunStepOutput.OutputField)
                : new ReturnedField(Name(name), ValueKindOf(type), [], IsReturned: false) { MayHoldCodes = false });
        }

        foreach (JsonProperty property in output.EnumerateObject().Where(property => !types.ContainsKey(property.Name)))
        {
            if (runStep && Workflows.CheckOutput.IsOwnField(property.Name))
            {
                // Feature 0051: its summary says it already.
                continue;
            }

            fields.Add(FieldOf(property.Name, type: null, property.Value, types));
        }

        return new ReturnedItem(seq, fields, IndentedOf(output), WithLinesOf(output, runStep)) { MayHoldCodes = runStep };
    }

    /// <summary>
    /// A run step's reply: its fields with their types (feature 0016, section 6). Recognised by shape, as the
    /// stored step_finished payload names no step kind: a marker there would be a change to stored events, and threads
    /// recorded before it would still need this (re-check of 476eff0, n5). An agent that declares exactly these three fields
    /// has its <c>output</c> drawn as a command's: cleaned and kept to its last lines, nothing hidden.
    /// </summary>
    /// <remarks>
    /// Feature 0028: its first three fields, and any of the fields a run step has returned since (<c>failures</c> and the
    /// baseline's), each with its type; a field of any other name or type is an agent's.
    /// </remarks>
    private static bool IsRunStep(IReadOnlyDictionary<string, string> types) =>
        Workflows.RunStepOutput.FirstTypes.All(pair => types.TryGetValue(pair.Key, out string? type) && type == pair.Value)
        && types.All(pair => Workflows.RunStepOutput.BaselineTypes.TryGetValue(pair.Key, out string? type) && type == pair.Value);

    /// <summary>What a gate shows for one <c>show:</c> field (feature 0016, section 5).</summary>
    public const string NoValue = "(none)";

    /// <summary>
    /// One field a gate shows (feature 0016, section 5), drawn as the returned block draws a field of <paramref name="type"/>;
    /// a value that is not there, or is null, reads <see cref="NoValue"/>.
    /// </summary>
    public static ReturnedField ShownField(string name, string? type, JsonElement? value) =>
        value is JsonElement given && given.ValueKind != JsonValueKind.Null
            ? FieldOf(name, type, given, new Dictionary<string, string>(StringComparer.Ordinal))
            : new ReturnedField(Name(name), ReturnedValueKind.Text, [NoValue]) { MayHoldCodes = false };

    private static ReturnedValueKind ValueKindOf(string? type) => type switch
    {
        "number" or "boolean" => ReturnedValueKind.Value,
        "one_of" => ReturnedValueKind.Status,
        "path" or "paths" => ReturnedValueKind.Paths,
        "list" => ReturnedValueKind.List,
        "objects" => ReturnedValueKind.Objects,
        _ => ReturnedValueKind.Text,
    };

    /// <param name="runOutput">
    /// A run step's <c>output</c>: a command's, cleaned as its row's is, and kept to its last lines. It alone may hold a code of Saffron's (feature 0048, AC-14): any other value
    /// has U+FFFD for a character nobody sees.
    /// </param>
    private static ReturnedField FieldOf(string name, string? type, JsonElement value, IReadOnlyDictionary<string, string> types, bool runOutput = false)
    {
        ReturnedValueKind kind = ValueKindOf(type);

        // A path keeps no line break or tab of its own: it is one line, and a link the file view opens (infosec over 4c, L-1).
        bool paths = kind == ReturnedValueKind.Paths;
        Func<string, string> shown = paths ? value => HiddenCharacters.Replace(value) : Shown;
        if (value.ValueKind != JsonValueKind.Array)
        {
            string returned = Scalar(value);
            ReturnedMeaning meaning = kind == ReturnedValueKind.Status ? MeaningOf(returned) : ReturnedMeaning.Plain;
            if (runOutput && value.ValueKind == JsonValueKind.String)
            {
                (List<string> last, string? note) = LastLines(Commands.OutputText.Clean(returned, complete: true));
                return new ReturnedField(Name(name), kind, last, meaning, Note: note);
            }

            IReadOnlyList<string> valueLines = kind == ReturnedValueKind.Text ? TextLines(shown(returned.ReplaceLineEndings("\n"))) : [shown(returned)];
            return new ReturnedField(Name(name), kind, valueLines, meaning, PathLines: paths ? 1 : 0) { MayHoldCodes = false };
        }

        // Infosec review of 3b, L-3: a list is drawn up to a point, so a long reply cannot hold up the window.
        int count = value.GetArrayLength();
        List<JsonElement> shownItems = [.. value.EnumerateArray().Take(MaxShownLines)];
        List<string> lines = [.. shownItems.Select(item => item.ValueKind == JsonValueKind.Object ? ObjectLine(item) : shown(Scalar(item)))];
        int pathLines = paths ? lines.Count : 0;
        List<IReadOnlyList<ReturnedPair>>? objects = kind == ReturnedValueKind.Objects
            ? [.. shownItems.Select(item => PairsOf(name, item, types))]
            : null;
        if (count > MaxShownLines)
        {
            string more = $"And {count - MaxShownLines} more.";
            lines.Add(more);
            objects?.Add([new ReturnedPair(string.Empty, more, Literal: false)]);
        }

        return new ReturnedField(Name(name), kind, lines, Objects: objects, PathLines: pathLines) { MayHoldCodes = false };
    }

    /// <summary>
    /// Feature 0022, AC-8: a text value as its lines. Whole up to <see cref="MaxTextLines"/>, then cut at its end with a line
    /// that counts the rest, as a list is (review of c90393f, M2): an agent's prose keeps its start.
    /// </summary>
    private static List<string> TextLines(string text)
    {
        List<string> lines = [.. text.TrimEnd('\n').Split('\n')];
        if (lines.Count <= MaxTextLines)
        {
            return lines;
        }

        int more = lines.Count - MaxTextLines;
        return [.. lines.Take(MaxTextLines), string.Create(CultureInfo.InvariantCulture, $"And {more} more lines.")];
    }

    /// <summary>
    /// A run step's output as its last <see cref="MaxShownLines"/> lines, and the note that counts those before them, drawn as a
    /// note (review of c90393f, M2): a command's end says how it went.
    /// </summary>
    private static (List<string> Lines, string? Note) LastLines(string cleaned)
    {
        List<string> lines = [.. Commands.OutputText.Lines(cleaned)];
        if (lines.Count <= MaxShownLines)
        {
            return (lines, null);
        }

        int earlier = lines.Count - MaxShownLines;
        return ([.. lines.Skip(earlier)], string.Create(CultureInfo.InvariantCulture, $"And {earlier} earlier lines."));
    }

    /// <summary>An object's pairs; a nested field declared a path, number or boolean is literal, drawn in Geist Mono.</summary>
    private static IReadOnlyList<ReturnedPair> PairsOf(string parent, JsonElement item, IReadOnlyDictionary<string, string> types) =>
        item.ValueKind != JsonValueKind.Object
            ? [new ReturnedPair(string.Empty, Shown(Scalar(item)), Literal: false)]
            : [.. item.EnumerateObject().Select(property => new ReturnedPair(
                Name(property.Name),
                Shown(Scalar(property.Value)),
                types.TryGetValue(parent + NestedSeparator + property.Name, out string? nested) && ValueKindOf(nested) is ReturnedValueKind.Value or ReturnedValueKind.Paths))];

    /// <summary>The returned JSON indented two spaces; past <see cref="MaxJsonLines"/>, cut with a line that counts the rest.</summary>
    private static string IndentedOf(JsonElement output)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, IndentedJson))
        {
            output.WriteTo(writer);
        }

        // Inside a string a line break or tab is an escape; the raw ones left are the indenting writer's own.
        return CutForView(HiddenCharacters.Replace(Encoding.UTF8.GetString(buffer.ToArray()).ReplaceLineEndings("\n"), keepLineBreaksAndTabs: true));
    }

    /// <summary>
    /// Feature 0022, AC-8: the returned JSON laid out as <see cref="IndentedOf"/> lays it out, but a string with a line end is
    /// drawn as its lines, each indented under its name, so a run step's output reads as the command printed it. Cut as the
    /// JSON is.
    /// </summary>
    /// <param name="runStep">A run step's reply: its <c>output</c> is a command's, cleaned as its row's is (review of c90393f, m5).</param>
    private static string WithLinesOf(JsonElement output, bool runStep)
    {
        StringBuilder text = new();
        WriteWithLines(text, output, indent: 0, runStep);
        return CutForView(HiddenCharacters.Replace(text.ToString().ReplaceLineEndings("\n"), keepLineBreaksAndTabs: true));
    }

    private const int JsonIndent = 2;

    private static void WriteWithLines(StringBuilder text, JsonElement value, int indent, bool runStep = false)
    {
        string inner = new(' ', indent + JsonIndent);
        switch (value.ValueKind)
        {
            case JsonValueKind.Object or JsonValueKind.Array:
                bool isObject = value.ValueKind == JsonValueKind.Object;
                List<(string? Name, JsonElement Value)> members = isObject
                    ? [.. value.EnumerateObject().Select(property => ((string?)property.Name, property.Value))]
                    : [.. value.EnumerateArray().Select(item => ((string?)null, item))];
                text.Append(isObject ? '{' : '[');
                if (members.Count == 0)
                {
                    text.Append(isObject ? '}' : ']');
                    return;
                }

                for (int index = 0; index < members.Count; index++)
                {
                    (string? name, JsonElement member) = members[index];
                    text.Append('\n').Append(inner);
                    if (name is not null)
                    {
                        text.Append(Quoted(name)).Append(':');
                    }

                    string? multi = member.ValueKind == JsonValueKind.String ? member.GetString() : null;
                    if (multi is not null && runStep && indent == 0 && name == Workflows.RunStepOutput.OutputField)
                    {
                        multi = Commands.OutputText.Clean(multi, complete: true);
                    }

                    if (multi is not null && multi.Contains('\n', StringComparison.Ordinal))
                    {
                        // Its lines between its quotes, one level in, each escaped as JSON escapes a string (a quote is \"), so
                        // none can pass for a field of the reply (infosec over c90393f, L-4).
                        string under = inner + new string(' ', JsonIndent);
                        text.Append(name is null ? "\"" : " \"");
                        // Only a quote is escaped: the lines sit one level deeper than the reply's fields and its closing quote, so
                        // an escaped quote is enough; hidden characters are drawn as escapes once, below, and a run step's
                        // cleaned \u{1B}… is not escaped twice (re-check of 476eff0).
                        foreach (string line in multi.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'))
                        {
                            text.Append('\n').Append(under).Append(line.Replace("\"", "\\\"", StringComparison.Ordinal));
                        }

                        text.Append('\n').Append(inner).Append('"');
                        if (index < members.Count - 1)
                        {
                            text.Append(',');
                        }

                        continue;
                    }

                    if (name is not null)
                    {
                        text.Append(' ');
                    }

                    WriteWithLines(text, member, indent + JsonIndent);
                    if (index < members.Count - 1)
                    {
                        text.Append(',');
                    }
                }

                text.Append('\n').Append(' ', indent).Append(isObject ? '}' : ']');
                return;
            case JsonValueKind.String:
                text.Append(Quoted(value.GetString()!));
                return;
            default:
                text.Append(value.GetRawText());
                return;
        }
    }

    private static string Quoted(string text) => "\"" + JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";

    /// <summary>A view's JSON past <see cref="MaxJsonLines"/> or <see cref="MaxJsonCharacters"/>, cut with a line that counts the rest.</summary>
    private static string CutForView(string full)
    {
        string[] lines = full.Split('\n');
        string shown = lines.Length <= MaxJsonLines ? full : string.Join('\n', lines.Take(MaxJsonLines));
        if (shown.Length > MaxJsonCharacters)
        {
            // Never half a surrogate pair at the cut (I-2).
            int cut = char.IsHighSurrogate(shown[MaxJsonCharacters - 1]) ? MaxJsonCharacters - 1 : MaxJsonCharacters;
            return shown[..cut] + string.Create(CultureInfo.InvariantCulture, $"\nAnd {full.Length - cut} more characters.");
        }

        return lines.Length <= MaxJsonLines ? shown : shown + $"\nAnd {lines.Length - MaxJsonLines} more lines.";
    }

    private static string ObjectLine(JsonElement item) =>
        string.Join(" · ", item.EnumerateObject().Select(property => $"{Name(property.Name)}: {Shown(Scalar(property.Value))}"));

    /// <summary>
    /// Infosec L-4 (2026-12-07 answers): a name or value the agent returned, drawn with each hidden character as U+FFFD, so
    /// none can reorder or hide text in the block. Only what is drawn is cleaned: a <c>one_of</c> value is matched as returned.
    /// </summary>
    private static string Name(string name) => HiddenCharacters.Replace(name);

    private static string Shown(string value) => HiddenCharacters.Replace(value, keepLineBreaksAndTabs: true);

    private static string Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(Scalar)),
        _ => value.GetRawText(),
    };

    /// <summary>
    /// The rows for a page of item events, each tool call with the status its result gives it.
    /// <paramref name="results"/> are the <c>tool_result</c> events whose <c>ref_seq</c> falls in the page,
    /// read separately so that a result past the page's end still counts (section 4.5).
    /// </summary>
    public static List<ThreadItem> ToItems(IEnumerable<StoredEvent> page, IReadOnlyList<StoredEvent> results) => ToItems(page, results, ReplyReader.Quiet);

    internal static List<ThreadItem> ToItems(IEnumerable<StoredEvent> page, IReadOnlyList<StoredEvent> results, ReplyReader replies)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(results);
        Dictionary<long, StoredEvent> byCall = [];
        foreach (StoredEvent result in results)
        {
            if (result.RefSeq is long call)
            {
                byCall[call] = result;
            }
        }

        List<ThreadItem> items = [];
        foreach (StoredEvent stored in page)
        {
            ThreadItem? item = Read(stored, replies);
            if (item is ToolCallItem call && byCall.TryGetValue(call.Seq, out StoredEvent? result))
            {
                item = WithResult(call, result);
            }

            if (item is not null)
            {
                items.Add(item);
            }
        }

        return items;
    }

    /// <summary>The call as its result leaves it. A result that cannot be read leaves the call as it was.</summary>
    public static ToolCallItem WithResult(ToolCallItem call, StoredEvent result)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(result);
        try
        {
            ToolResultPayload payload = JsonSerializer.Deserialize(result.PayloadJson, EventJson.Default.ToolResultPayload)!;
            // Feature 0022, AC-5: a command's tail kept before its output was cleaned is cleaned as it is drawn. So is any other call's (feature 0048, AC-4), but a connection's, which always was.
            string? tail = payload.Tail is not string kept || call.Kind == ToolKind.Connection ? payload.Tail
                : call.Kind == ToolKind.Command ? Commands.OutputText.Clean(kept, complete: true) : Commands.OutputText.Plain(kept);
            RegistryUse? registries = payload.Reached is null && payload.Refused is null
                ? null
                : new RegistryUse(payload.Reached ?? [], payload.ReachedMore ?? 0, payload.Refused ?? [], payload.RefusedMore ?? 0);
            return call with
            {
                Status = StatusOf(payload.Outcome),
                Tail = tail,
                Decision = ToolDecisions.Parse(payload.Decision),
                Network = payload.Network == true,
                Registries = registries,

                // Feature 0034, AC-9 (review round 2, suggestion 8): an agent's call of a listed line learns its source only when
                // Saffron decides it, so its result says it.
                CommandOrigin = call.CommandOrigin ?? Projects.ProjectCommandSets.OriginNamed(payload.Source),
                CommandName = call.CommandName ?? payload.Name,
                Run = call.Run is CommandRun run ? CommandRuns.Ended(run, payload) : null,
                CanRunAgain = call.Kind == ToolKind.Command && CommandRuns.RanIn(payload) is not null,
                Why = payload.Why switch { [var first] => new WhyLines(first), [var first, var second, ..] => new WhyLines(first, second), _ => null },
                Note = call.Kind == ToolKind.Command ? payload.Note : null,
                Covered = call.Kind == ToolKind.Command && (payload.Covered ?? payload.NotCovered) is not null ? new CheckCovered(payload.Covered ?? [], payload.NotCovered ?? []) : null,
                Opened = payload.Told is string told ? new WhyOpened(Commands.OutputText.Clean(told, complete: true), payload.Apart is string apart ? Commands.OutputText.Clean(apart, complete: true) : null) : null,
                CallEnd = call.Kind == ToolKind.Connection ? ThreadEngine.CallEndOf(tail) : ConnectionCallEnd.None,
                Checker = NoteOf(payload.Checker, call.Run),
                FileCheck = payload.Check switch { LoadsName => FileCheckResult.Loads, DoesNotLoadName => FileCheckResult.DoesNotLoad, _ => FileCheckResult.None },
            };
        }
        catch (JsonException)
        {
            return call;
        }
    }

    /// <summary>
    /// What the row says of the checker's answer (feature 0046, AC-13), with the sites of an allowed network command (feature 0056, AC-3).
    /// </summary>
    internal static CheckerNote? NoteOf(CheckedPayload? answer, CommandRun? run) =>
        answer is null ? null
        : !answer.Allowed ? new CheckerNote(CheckerDecision.Refused, answer.Reason)
        : answer.Network == true && SitesOf(answer.Sites, run) is { Count: > 0 } sites
            ? new CheckerNote(CheckerDecision.Allowed, answer.Reason, string.Join(", ", sites)) { Registries = answer.Registries == true }
        : new CheckerNote(CheckerDecision.Allowed, answer.Reason);

    /// <summary>
    /// The sites a network request asked for (feature 0056, AC-3): the stored ones, and only for an event from before they were stored, those in the command's text, of which one
    /// that isn't there whole names none. One stored in any other form than Saffron stores them in is left out.
    /// </summary>
    internal static IReadOnlyList<string> SitesOf(IReadOnlyList<string>? stored, CommandRun? run) =>
        stored?.Where(IsCanonical).ToList() ?? (run is { IsWhole: true, HoldsCodes: false } ? Permissions.NetworkCommand.Hosts(run.Text, static _ => true) : null) ?? [];

    private static bool IsCanonical(string? site) =>
        site is not null && !site.Contains('*', StringComparison.Ordinal) && Commands.Registry.RegistryHosts.Check(site).Entry == site;

    private const string LoadsName = "loads";
    private const string DoesNotLoadName = "does_not_load";

    /// <summary>A check's result as its <c>tool_result</c> names it (feature 0038, AC-10); null when there was none.</summary>
    public static string? CheckName(FileCheckResult check) => check switch
    {
        FileCheckResult.Loads => LoadsName,
        FileCheckResult.DoesNotLoad => DoesNotLoadName,
        _ => null,
    };

    /// <summary>The parts of a search's target as its row draws them (feature 0047, DQ-276); null for a call that is none, or whose record doesn't fit its target.</summary>
    public static SearchShown? SearchOf(ToolCallPayload call)
    {
        ArgumentNullException.ThrowIfNull(call);
        int added = call.FilterAdded ?? 0;
        return call.FilterAt is int at && at >= 0 && added >= 0 && at + added <= call.Target.Length
            ? new SearchShown(Text.ServerText.OnOneLine(call.Target[..at]), Text.ServerText.OnOneLine(call.Target[at..^added]), added > 0)
            : null;
    }

    /// <summary>A connection's tool is told by its call's own field (feature 0039), never by its effect or name; any other by its effect.</summary>
    public static ToolKind KindOf(ToolCallPayload call)
    {
        ArgumentNullException.ThrowIfNull(call);
        return call.Connection is null ? KindOf(call.Effect) : ToolKind.Connection;
    }

    /// <summary>D-15: the row's colour comes from what the tool does, never from its name.</summary>
    public static ToolKind KindOf(string effect) => effect switch
    {
        "reads" or "writes" => ToolKind.File,
        "runs" => ToolKind.Command,
        _ => ToolKind.Other,
    };

    public static ToolCallStatus StatusOf(string outcome) => outcome switch
    {
        ToolOutcomes.Succeeded => ToolCallStatus.Succeeded,
        ToolOutcomes.Denied => ToolCallStatus.Denied,
        ToolOutcomes.Interrupted => ToolCallStatus.Interrupted,
        ToolOutcomes.Refused => ToolCallStatus.Refused,
        _ => ToolCallStatus.Failed,
    };

    public static EventLogRow ToRow(StoredEvent stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return new EventLogRow(stored.Seq, stored.At, stored.Kind, stored.StepExecutionId, Fields(stored));
    }

    private static List<EventLogField> Fields(StoredEvent stored)
    {
        List<EventLogField> fields = [];
        try
        {
            switch (stored.Kind)
            {
                case EventKinds.Message:
                    MessagePayload message = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.MessagePayload)!;
                    fields.Add(new EventLogField("role", message.Role));
                    fields.Add(Number("chars", message.Text.Length));
                    if (message.Interrupted == true)
                    {
                        fields.Add(new EventLogField("interrupted", "true"));
                    }

                    if (message.Origin is string origin)
                    {
                        fields.Add(new EventLogField("origin", origin));
                    }

                    // Feature 0044, AC-18: how many, never a command or a line.
                    if (message.Said().AttachmentCount is > 0 and int attachments)
                    {
                        fields.Add(Number("attachments", attachments));
                    }

                    break;
                case EventKinds.ToolCall:
                    // Never the target, the input or a path (section 4.5).
                    ToolCallPayload call = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ToolCallPayload)!;
                    // Feature 0039, AC-20: nor a server's name for its tool.
                    fields.Add(new EventLogField("tool", call.Connection is null ? Text.ServerText.ToolName(call.Tool) : Permissions.PermissionRules.ConnectionAllowanceName));
                    fields.Add(new EventLogField("effect", call.Effect));
                    fields.Add(new EventLogField("verdict", call.Verdict));
                    fields.Add(Number("input_chars", call.InputChars));
                    fields.Add(Flag("in_blob", stored.BlobRef is not null));
                    break;
                case EventKinds.ToolResult:
                    ToolResultPayload result = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ToolResultPayload)!;
                    fields.Add(Number("call_seq", stored.RefSeq ?? 0));
                    fields.Add(new EventLogField("outcome", result.Outcome));
                    fields.Add(Number("output_chars", result.OutputChars));
                    fields.Add(Flag("in_blob", stored.BlobRef is not null));
                    break;
                case EventKinds.Request:
                    // Never the command, the offer's words or the reason (feature 0003, section 5.2).
                    RequestPayload request = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.RequestPayload)!;
                    if (request.Kind is string asked)
                    {
                        // Feature 0016, section 5: a gate's request names its step; nothing of what it shows.
                        fields.Add(new EventLogField("kind", asked));
                        fields.Add(new EventLogField("step", request.Step ?? string.Empty));
                        break;
                    }

                    fields.Add(new EventLogField("tool", Text.ServerText.ToolName(request.Tool)));
                    fields.Add(new EventLogField("rule", request.Rule));
                    fields.Add(new EventLogField("offer", request.Offer));
                    if (request.Allowance is string offered)
                    {
                        // Feature 0031, AC-3: which allowance the card offered, by name.
                        fields.Add(new EventLogField("allowance", offered));
                    }

                    break;
                case EventKinds.ConnectionLeftOut:
                    // Feature 0039: not the connection's name, which the row says.
                    ConnectionLeftOutPayload without = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ConnectionLeftOutPayload)!;
                    fields.Add(new EventLogField("code", without.Code));
                    if (without.Tools is int tools)
                    {
                        fields.Add(Number("tools", tools));
                    }

                    break;
                case EventKinds.AllowanceGiven or EventKinds.AllowanceWithdrawn:
                    // Feature 0031, AC-7: the allowance's name only.
                    AllowancePayload allowance = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.AllowancePayload)!;
                    fields.Add(new EventLogField("allowance", allowance.Allowance));
                    break;
                case EventKinds.CheckerSwitched:
                    CheckerSwitchedPayload switched = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.CheckerSwitchedPayload)!;
                    fields.Add(Flag("on", switched.On));
                    if (switched.Model is string by)
                    {
                        fields.Add(new EventLogField("model", by));
                        fields.Add(Flag("untested", switched.Untested == true));
                        if (switched.Explanation is int explanation)
                        {
                            fields.Add(Number("explanation", explanation));
                        }
                    }

                    break;
                case EventKinds.Decision:
                    // Never the note or a rule's words.
                    DecisionPayload decision = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.DecisionPayload)!;
                    if (decision.Kind is string answered)
                    {
                        // Feature 0016: what the decision answered, such as rounds_exhausted.
                        fields.Add(new EventLogField("kind", answered));
                    }

                    fields.Add(new EventLogField("outcome", decision.Outcome));
                    fields.Add(new EventLogField("by", decision.By));
                    if (decision.Scope is string scope)
                    {
                        fields.Add(new EventLogField("scope", scope));
                    }

                    fields.Add(Number("note_chars", decision.NoteChars));
                    break;
                case EventKinds.StepStarted:
                    StepStartedPayload started = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StepStartedPayload)!;
                    fields.Add(new EventLogField("agent", started.Agent));
                    fields.Add(new EventLogField("model", started.Model));
                    fields.Add(new EventLogField("run_id", started.RunId));
                    if (started.Attempt is int attempt)
                    {
                        fields.Add(Number("attempt", attempt));
                    }

                    break;
                case EventKinds.StepFinished:
                    // Feature 0008, AC-7: counts and a size, never a returned value or a reason's words.
                    StepFinishedPayload finished = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StepFinishedPayload)!;
                    fields.Add(new EventLogField("outcome", finished.Outcome));
                    if (finished.Output is { ValueKind: JsonValueKind.Object } output)
                    {
                        fields.Add(Number("fields", output.EnumerateObject().Count()));
                        fields.Add(Number("output_chars", output.GetRawText().Length));
                    }

                    if (finished.Problems is { Count: > 0 } problems)
                    {
                        fields.Add(Number("problems", problems.Count));
                    }

                    if (finished.Skipped is string skippedFor)
                    {
                        // Feature 0035, AC-3: a step Saffron passed over once begun, as a code.
                        fields.Add(new EventLogField("skipped", skippedFor));
                    }

                    break;
                case EventKinds.Handoff:
                    // Feature 0013, AC-11: the two step ids, nothing else.
                    HandoffPayload handoff = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.HandoffPayload)!;
                    fields.Add(new EventLogField("from", handoff.From));
                    fields.Add(new EventLogField("to", handoff.To));
                    break;
                case EventKinds.Condition:
                    // Feature 0016, AC-12: where, which kind and the result; never a value the condition read.
                    ConditionPayload condition = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ConditionPayload)!;
                    fields.Add(new EventLogField("path", PathText(condition.Path)));
                    fields.Add(new EventLogField("kind", condition.Kind));
                    fields.Add(Flag("result", condition.Result));
                    if (condition.Round is int round)
                    {
                        fields.Add(Number("round", round));
                    }

                    break;
                case EventKinds.ReportWritten:
                    // Feature 0016, section 8: the path is the thread's own; the event log shows that a report was written, nothing of where.
                    break;
                case EventKinds.CommitMade:
                    // Feature 0020: the commit's short id, how it was covered and the message's length; never the message, the branch or a path.
                    CommitMadePayload made = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.CommitMadePayload)!;
                    fields.Add(new EventLogField("commit", made.Commit.Length <= ShownCommitLength ? made.Commit : made.Commit[..ShownCommitLength]));
                    fields.Add(Number("reviews", made.Reviews?.Count ?? 0));
                    fields.Add(Flag("without_review", made.WithoutReview == true));
                    fields.Add(Number("message_chars", made.Message.Length));
                    fields.Add(Flag("hooks_ran", made.HooksRan == true));
                    fields.Add(Flag("changed_by_hooks", made.ChangedByHooks == true));
                    break;
                case EventKinds.BranchPushed:
                    // Feature 0035, AC-11 and AC-14: the remote's name, the commit's short id, hooks and upstream; never a URL or a branch.
                    BranchPushedPayload pushed = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.BranchPushedPayload)!;
                    fields.Add(new EventLogField("remote", HiddenCharacters.Replace(pushed.Remote)));
                    fields.Add(new EventLogField("commit", pushed.Commit.Length <= ShownCommitLength ? pushed.Commit : pushed.Commit[..ShownCommitLength]));
                    fields.Add(Flag("hooks_ran", pushed.HooksRan));
                    fields.Add(Flag("set_upstream", pushed.SetUpstream));
                    break;
                case EventKinds.PullRequestOpened:
                    // Feature 0036, AC-8 and AC-15: the host, the number, the flags and the head's short id; never a title, body, repository or address.
                    PullRequestOpenedPayload opened = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.PullRequestOpenedPayload)!;
                    fields.Add(new EventLogField("host", HiddenCharacters.Replace(opened.Host)));
                    fields.Add(Number("number", opened.Number));
                    fields.Add(Flag("draft", opened.Draft));
                    fields.Add(Flag("already_open", opened.AlreadyOpen));
                    fields.Add(new EventLogField("head_commit", opened.HeadCommit.Length <= ShownCommitLength ? opened.HeadCommit : opened.HeadCommit[..ShownCommitLength]));
                    break;
                case EventKinds.ChecksFinished:
                    // Feature 0036, AC-10: the conclusion and the counts; never a check's name.
                    ChecksFinishedPayload checks = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ChecksFinishedPayload)!;
                    fields.Add(new EventLogField("conclusion", checks.Conclusion));
                    fields.Add(Number("total", checks.Total));
                    fields.Add(Number("passed", checks.Passed));
                    fields.Add(Number("failed", checks.Failed));
                    fields.Add(Number("running", checks.Running));
                    fields.Add(Number("waited_ms", checks.WaitedMs));
                    break;
                case EventKinds.WorktreeRemovedAfterMerge:
                    fields.Add(Flag("branch_deleted", JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.WorktreeRemovedPayload)!.BranchDeleted));
                    break;
                case EventKinds.WorktreeKept:
                    fields.Add(new EventLogField("reason", JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.WorktreeKeptPayload)!.Reason));
                    break;
                case EventKinds.ReviewWaived:
                    // Feature 0020, AC-5: that the user chose it; the tree is the thread's own and not shown.
                    break;
                case EventKinds.Skipped:
                    SkippedPayload skipped = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.SkippedPayload)!;
                    fields.Add(new EventLogField("step", skipped.Step));
                    fields.Add(new EventLogField("path", PathText(skipped.Path)));
                    if (skipped.Reason is string reason)
                    {
                        // ADR 0064: why, as a code; never a command.
                        fields.Add(new EventLogField("reason", reason));
                    }

                    break;
                case EventKinds.Usage:
                    UsagePayload usage = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.UsagePayload)!;
                    fields.Add(Number("input_tokens", usage.InputTokens));
                    fields.Add(Number("output_tokens", usage.OutputTokens));
                    fields.Add(Number("cache_read_tokens", usage.CacheReadTokens));
                    fields.Add(Number("cache_write_tokens", usage.CacheWriteTokens));
                    fields.Add(Number("duration_ms", usage.DurationMs));
                    fields.Add(Number("provider_duration_ms", usage.ProviderDurationMs));
                    break;
                case EventKinds.StateChanged:
                    StateChangedPayload changed = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StateChangedPayload)!;
                    fields.Add(new EventLogField("from", changed.From));
                    fields.Add(new EventLogField("to", changed.To));
                    if (changed.Reason is not null)
                    {
                        fields.Add(new EventLogField("reason", changed.Reason));
                    }

                    break;
                case EventKinds.Error:
                    ErrorPayload error = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ErrorPayload)!;
                    fields.Add(new EventLogField("kind", error.Kind));
                    fields.Add(new EventLogField("code", error.Code));
                    fields.Add(new EventLogField("retryable", error.Retryable ? "true" : "false"));
                    break;
                case EventKinds.Snapshot:
                    // Feature 0005, section 7.2: never a path, a file name or a count of files.
                    SnapshotPayload snapshot = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.SnapshotPayload)!;
                    fields.Add(new EventLogField("kind", snapshot.Kind));
                    fields.Add(new EventLogField("outcome", snapshot.Outcome));
                    if (snapshot.N is int number)
                    {
                        fields.Add(Number("n", number));
                    }

                    if (snapshot.Commit is string commit)
                    {
                        fields.Add(new EventLogField("commit", commit.Length <= ShownCommitLength ? commit : commit[..ShownCommitLength]));
                    }

                    if (snapshot.Code is string code)
                    {
                        fields.Add(new EventLogField("code", code));
                    }

                    break;
                default:
                    break;
            }
        }
        catch (JsonException)
        {
            fields.Clear();
        }

        return fields;
    }

    /// <summary>A workflow path in the event log (feature 0016): each frame's index, with <c>@round</c> or <c>:branch</c>, joined by dots.</summary>
    private static string PathText(IReadOnlyList<CursorFrame> path) => string.Join('.', path.Select(frame =>
        frame.I.ToString(CultureInfo.InvariantCulture)
        + (frame.Round is int round ? "@" + round.ToString(CultureInfo.InvariantCulture) : string.Empty)
        + (frame.Branch is string branch ? ":" + branch : string.Empty)));

    private static EventLogField Number(string name, long value) => new(name, value.ToString(CultureInfo.InvariantCulture));

    private static EventLogField Flag(string name, bool value) => new(name, value ? "true" : "false");
}
