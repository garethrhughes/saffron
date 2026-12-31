using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>The user's no to a command since Saffron started, kept beside the stored ones as the store may not have written it.</summary>
/// <param name="Seq">Its place among the thread's events.</param>
/// <param name="Programs">What the denied command starts; null when that can't be told.</param>
internal sealed record DenialInMemory(long Seq, IReadOnlySet<string>? Programs);

/// <summary>
/// What a thread's stored events say against running a command without anyone being asked (feature 0056, AC-10 to AC-10b), and which steps' lines the user allowed (AC-8). It is
/// looked at for each plain read, so a thread keeps the last one with how far it goes, and goes on from there only once something that counts was stored
/// (<see cref="Counts"/>). It never changes: another is made. Rebuilt from the events alone, so a restart changes nothing.
/// </summary>
internal sealed class UnaskedHistory
{
    /// <summary>The kinds it is read from. A denied command's own call is read for its text besides.</summary>
    public static readonly IReadOnlyList<string> Kinds = [EventKinds.Message, EventKinds.Request, EventKinds.Decision];

    /// <summary>That of a thread in which nothing has been stored.</summary>
    public static readonly UnaskedHistory Empty = new();

    /// <summary>By <see cref="CheckerHistory.KeyOf"/>, what the user said no to and hasn't allowed since: a message changes nothing of it.</summary>
    private readonly HashSet<string> _denied;

    /// <summary>For each such no since the user's last message, the programs of what was denied; null for one that couldn't be read.</summary>
    private readonly Dictionary<string, IReadOnlySet<string>?> _programs;

    private readonly HashSet<string> _steps;

    /// <summary>By its key, what the approving agent refused since the user's last message, and they haven't allowed: another command it allows says nothing of these.</summary>
    private readonly HashSet<string> _refusedKeys;

    /// <summary>As <see cref="_refusedKeys"/>, by the text alone, for a workflow's step: its request keeps no key.</summary>
    private readonly HashSet<string> _refusedTexts;

    /// <summary>The calls of refused steps whose text isn't to hand: nothing runs unasked until the user allows that step or sends a message.</summary>
    private readonly HashSet<long> _refusedUnread;

    /// <summary>As <see cref="_denied"/>, by the text alone, for a no stored before 2026-12-28, which kept no key.</summary>
    private readonly HashSet<string> _deniedTexts;

    /// <summary>The approving agent refused a command, and has allowed no build, test or listed command since, nor has the user sent a message.</summary>
    private bool _refused;

    private UnaskedHistory(UnaskedHistory? from = null)
    {
        _denied = new(from?._denied ?? [], StringComparer.Ordinal);
        _programs = new(from?._programs ?? [], StringComparer.Ordinal);
        _steps = new(from?._steps ?? [], StringComparer.Ordinal);
        _refusedKeys = new(from?._refusedKeys ?? [], StringComparer.Ordinal);
        _refusedTexts = new(from?._refusedTexts ?? [], StringComparer.Ordinal);
        _refusedUnread = [.. from?._refusedUnread ?? []];
        _deniedTexts = new(from?._deniedTexts ?? [], StringComparer.Ordinal);
        _refused = from?._refused == true;
        MessageSeq = from?.MessageSeq ?? 0;
    }

    /// <summary>Every event up to this one is in it.</summary>
    public long UpTo { get; private init; }

    /// <summary>The user's last message among them; 0 when there is none.</summary>
    private long MessageSeq { get; set; }

    /// <summary>Whether an event can change it. What a command that ran unasked stores can't, so the next such command reads nothing.</summary>
    public static bool Counts(StoredEvent stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return stored.Kind switch
        {
            EventKinds.Message => Read(stored, EventJson.Default.MessagePayload) is MessagePayload message && CheckerQuestion.IsTheUsers(message),
            EventKinds.Request => IsARefusedStep(stored),
            EventKinds.Decision => Read(stored, EventJson.Default.DecisionPayload) is { Kind: null } decision && (IsTheUsers(decision) || IsTheCheckers(decision)),
            _ => false,
        };
    }

    /// <param name="events">Those of <see cref="Kinds"/> after <see cref="UpTo"/>, oldest first.</param>
    /// <param name="upTo">How far they go.</param>
    /// <param name="commandsOf">What the call of a seq was to run: a line, or each of a check's; none for a call that isn't a command's, and null when it isn't to hand.</param>
    /// <param name="systemProgram">Whether a program is found in the system's own folders (<see cref="SystemPrograms"/>).</param>
    public async Task<UnaskedHistory> AfterAsync(IReadOnlyList<StoredEvent> events, long upTo, Func<long, Task<IReadOnlyList<string>?>> commandsOf, Func<string, bool> systemProgram)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(commandsOf);
        UnaskedHistory next = new(this) { UpTo = upTo };
        foreach (StoredEvent stored in events)
        {
            Task<IReadOnlyList<string>?> Commands() => stored.RefSeq is long call ? commandsOf(call) : Task.FromResult<IReadOnlyList<string>?>(null);
            if (stored.Kind == EventKinds.Message && Counts(stored))
            {
                next._programs.Clear();
                next._refused = false;
                next._refusedKeys.Clear();
                next._refusedTexts.Clear();
                next._refusedUnread.Clear();
                next.MessageSeq = stored.Seq;
            }
            else if (stored.Kind == EventKinds.Request && IsARefusedStep(stored))
            {
                next._refused = true;
                if (await Commands().ConfigureAwait(false) is { } texts)
                {
                    next._refusedTexts.UnionWith(texts);
                }
                else
                {
                    next._refusedUnread.Add(stored.RefSeq ?? stored.Seq);
                }
            }
            else if (stored.Kind == EventKinds.Decision && Read(stored, EventJson.Default.DecisionPayload) is { Kind: null } decision)
            {
                if (IsTheUsers(decision))
                {
                    await next.AddUsersAsync(stored, decision, Commands).ConfigureAwait(false);
                }
                else if (IsTheCheckers(decision))
                {
                    if (!decision.Checker!.Allowed && decision.CommandKey is string refused)
                    {
                        next._refusedKeys.Add(refused);
                    }

                    next._refused = !decision.Checker.Allowed || (next._refused && !await IsOfABuildAsync(decision, Commands, systemProgram).ConfigureAwait(false));
                }
            }
        }

        return next;
    }

    /// <summary>AC-8: the user allowed this line, by its key, on the card of a workflow's <c>run</c> step, and hasn't said no to it since. A thread has one workflow.</summary>
    public bool AllowedAsAStep(string key) => _steps.Contains(key);

    /// <summary>Whether none of it speaks against the command.</summary>
    /// <param name="key">What <paramref name="command"/> is known by in the folder it starts in.</param>
    /// <param name="inMemory">By their keys, the user's denials since Saffron started, which the store may not have.</param>
    public bool LetsRun(string command, string key, UnaskedKind kind, IReadOnlyDictionary<string, DenialInMemory>? inMemory = null) =>
        !IsDenied(command, key, inMemory) && !_refusedKeys.Contains(key) && !_refusedTexts.Contains(command) && _refusedUnread.Count == 0
        && (kind == UnaskedKind.Reading || !_refused) && StartsNothingDenied(command, inMemory);

    /// <summary>AC-10: the user said no to this very command and hasn't allowed it since, so it is theirs: it neither runs unasked nor is the approving agent asked.</summary>
    /// <inheritdoc cref="LetsRun" path="/param"/>
    public bool IsDenied(string command, string key, IReadOnlyDictionary<string, DenialInMemory>? inMemory = null) =>
        _denied.Contains(key) || _deniedTexts.Contains(command) || inMemory?.ContainsKey(key) == true;

    /// <summary>AC-10a. A message ends it for a denial in memory as for a stored one.</summary>
    private bool StartsNothingDenied(string command, IReadOnlyDictionary<string, DenialInMemory>? inMemory)
    {
        List<IReadOnlySet<string>?> denied = [.. _programs.Values, .. (inMemory?.Values ?? []).Where(denial => denial.Seq > MessageSeq && denial.Programs is not { Count: 0 }).Select(denial => denial.Programs)];
        return denied.Count == 0
            || (denied.TrueForAll(programs => programs is not null) && CommandPrograms.Of(command) is { } own && !denied.Exists(programs => programs!.Overlaps(own)));
    }

    private async Task AddUsersAsync(StoredEvent stored, DecisionPayload decision, Func<Task<IReadOnlyList<string>?>> commands)
    {
        // A call that isn't a command's is only read where the decision doesn't say what it was to.
        IReadOnlyList<string>? texts = null;
        if (decision.Command is null)
        {
            texts = await commands().ConfigureAwait(false);
            if (texts is { Count: 0 })
            {
                return;
            }
        }

        // Running it without the network it asked for is a no to it as it was asked.
        bool allowed = decision is { Outcome: ThreadEngine.Allow, Network: not false };
        IReadOnlyList<string> keys = decision.CommandKey is string one ? [one] : decision.CommandKeys ?? [];
        if (allowed)
        {
            if (stored.RefSeq is long call)
            {
                _refusedUnread.Remove(call);
            }

            if (_deniedTexts.Count + _refusedTexts.Count > 0 && (texts ?? await commands().ConfigureAwait(false)) is { } allowedTexts)
            {
                _deniedTexts.ExceptWith(allowedTexts);
                _refusedTexts.ExceptWith(allowedTexts);
                foreach (string text in allowedTexts)
                {
                    _programs.Remove(TextKey(text));
                }
            }

            foreach (string key in keys)
            {
                _denied.Remove(key);
                _refusedKeys.Remove(key);
                _programs.Remove(key);
                if (decision.Step == true)
                {
                    _steps.Add(key);
                }
            }

            return;
        }

        _denied.UnionWith(keys);
        _steps.ExceptWith(keys);
        texts ??= await commands().ConfigureAwait(false);
        if (keys.Count == 0 && texts is not null)
        {
            _deniedTexts.UnionWith(texts);
            keys = [.. texts.Select(TextKey)];
        }

        IReadOnlySet<string>? programs = ProgramsOf(texts);
        if (programs is { Count: 0 })
        {
            return;
        }

        // Where nothing says which command it was, only a message ends what it keeps back.
        foreach (string key in keys.Count > 0 ? keys : ["event " + stored.Seq])
        {
            _programs[key] = programs;
        }
    }

    /// <summary>Stands in <see cref="_programs"/> for a command that has no key, which is hexadecimal.</summary>
    private static string TextKey(string command) => "text " + command;

    /// <summary>What the commands the user said no to in one answer start; null when that can't be told of one of them, or nothing says which they were.</summary>
    public static IReadOnlySet<string>? ProgramsOf(IReadOnlyList<string>? commands)
    {
        if (commands is not { Count: > 0 })
        {
            return null;
        }

        HashSet<string> all = new(StringComparer.Ordinal);
        foreach (string command in commands)
        {
            if (CommandPrograms.OfDenied(command) is not { } programs)
            {
                return null;
            }

            all.UnionWith(programs);
        }

        return all;
    }

    /// <summary>AC-10b: an allow ends it when it is of what would run unasked but for the refusal. With the network it was asked for another reason.</summary>
    private static async Task<bool> IsOfABuildAsync(DecisionPayload decision, Func<Task<IReadOnlyList<string>?>> commands, Func<string, bool> systemProgram) =>
        decision.Rule != PermissionRules.Network && decision.Checker!.Network != true
        && (decision.Rule == PermissionRules.ProjectCommand
            || (await commands().ConfigureAwait(false) is [var only] && CommandAllowances.Classify(only, systemProgram) == ThreadAllowance.BuildsAndTests));

    /// <summary>One stored before 2026-12-28 doesn't say whether it was a command's, and neither does one to anything else since.</summary>
    private static bool IsTheUsers(DecisionPayload decision) => decision is { By: PermissionBy.User, Command: not false };

    private static bool IsTheCheckers(DecisionPayload decision) => decision is { By: PermissionBy.Checker, Checker: not null };

    /// <summary>The model refused a workflow's step, which the user was asked about for that.</summary>
    private static bool IsARefusedStep(StoredEvent stored) => Read(stored, EventJson.Default.RequestPayload) is { Checker: CheckerOutcomes.RefusedStep };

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
