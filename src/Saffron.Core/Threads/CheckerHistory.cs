using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// What a thread's stored events say for the checker's next request (feature 0046, AC-7, AC-15 and AC-16): the messages, the commands the user allowed, and the counts since the
/// user last answered a command's card or sent a message. Nothing is counted in memory, so a restart changes nothing and no step has a count of its own.
/// </summary>
internal sealed class CheckerHistory
{
    public const int MostInARow = 3;
    public const int MostRefusals = 5;

    /// <summary>In the owner's own threads the longest stretch between two messages asked for 35 approvals (measured 2026-12-28), so this stops only a thread that keeps asking.</summary>
    public const int MostAnswers = 100;
    public const int MostNetworkAllows = 10;

    /// <summary>The most refusals a card lists: the newest.</summary>
    public const int MostListed = 5;

    /// <summary>The kinds it is read from.</summary>
    public static readonly IReadOnlyList<string> Kinds = [EventKinds.Message, EventKinds.ToolCall, EventKinds.Decision];

    private readonly List<MessagePayload> _messages = [];
    private readonly Dictionary<long, ToolCallPayload> _calls = [];
    private readonly HashSet<string> _allowedByUser = new(StringComparer.Ordinal);
    private readonly HashSet<string> _refusedKeys = new(StringComparer.Ordinal);
    private readonly List<CheckerRefusal> _refused = [];
    private int _inARow;
    private int _refusals;
    private int _answers;
    private int _networkAllows;
    private bool _networkRefused;

    /// <summary>What the user said no to, by <see cref="KeyOf"/>: theirs until they allow that very command.</summary>
    private readonly HashSet<string> _deniedKeys = new(StringComparer.Ordinal);

    /// <summary>What the user said no to the network for: only their yes to that very command with the network takes it back, never one without it.</summary>
    private readonly HashSet<string> _networkDeniedKeys = new(StringComparer.Ordinal);
    private bool _networkDenied;

    private CheckerHistory()
    {
    }

    public IReadOnlyList<MessagePayload> Messages => _messages;

    /// <summary>Every call the thread asked for, by its seq.</summary>
    public IReadOnlyDictionary<long, ToolCallPayload> Calls => _calls;

    /// <summary>The newest of what was refused, oldest first.</summary>
    public IReadOnlyList<CheckerRefusal> Refused => [.. _refused.Skip(_refused.Count - MostListed)];

    /// <param name="events">The thread's events of <see cref="Kinds"/>, oldest first.</param>
    public static CheckerHistory Of(IEnumerable<StoredEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        CheckerHistory history = new();
        foreach (StoredEvent stored in events)
        {
            history.Add(stored);
        }

        return history;
    }

    /// <summary>What names one command started in one folder, to know it again.</summary>
    public static string KeyOf(string command, string startFolder) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{startFolder.Length}\n{startFolder}\n{command}"))));

    /// <summary>The user allowed this very command, by its <see cref="KeyOf"/>, in this thread, by its card. A decision stored with no key says nothing.</summary>
    public bool UserAllowed(string key) => _allowedByUser.Contains(key);

    /// <summary>Why the next request is the user's, one of <see cref="CheckerOutcomes"/>; null when the checker may be asked.</summary>
    public string? UsersTurn(string key, bool asksForNetwork) =>
        _deniedKeys.Contains(key) ? CheckerOutcomes.DeniedByUser
        : asksForNetwork && (_networkDenied || _networkDeniedKeys.Contains(key)) ? CheckerOutcomes.NetworkDeniedByUser
        : _refusedKeys.Contains(key) ? CheckerOutcomes.RefusedBefore
        : _inARow >= MostInARow ? CheckerOutcomes.RefusedInARow
        : _refusals >= MostRefusals ? CheckerOutcomes.RefusedOften
        : asksForNetwork && _networkRefused ? CheckerOutcomes.NetworkRefusedBefore
        : _answers >= MostAnswers ? CheckerOutcomes.ManyAnswers
        : asksForNetwork && _networkAllows >= MostNetworkAllows ? CheckerOutcomes.ManyNetworkAllows
        : null;

    private void Add(StoredEvent stored)
    {
        switch (stored.Kind)
        {
            case EventKinds.Message when Read(stored, EventJson.Default.MessagePayload) is MessagePayload message:
                _messages.Add(message);
                if (CheckerQuestion.IsTheUsers(message))
                {
                    UserAnswered(allowed: true);
                }

                break;
            case EventKinds.ToolCall when Read(stored, EventJson.Default.ToolCallPayload) is ToolCallPayload call:
                _calls[stored.Seq] = call;
                break;
            case EventKinds.Decision when Read(stored, EventJson.Default.DecisionPayload) is { Kind: null } decision:
                Add(stored.RefSeq, decision);
                break;
        }
    }

    private void Add(long? callSeq, DecisionPayload decision)
    {
        string? command = callSeq is long seq && _calls.TryGetValue(seq, out ToolCallPayload? call) ? CommandRuns.CommandIn(call.Input) : null;
        if (decision is { By: PermissionBy.User, Command: true })
        {
            bool allowed = decision.Outcome == ThreadEngine.Allow;
            UserAnswered(allowed);
            bool withoutNetwork = decision.Network == false;
            _networkDenied |= withoutNetwork;
            IReadOnlyList<string> keys = decision.CommandKey is string one ? [one] : decision.CommandKeys ?? [];
            foreach (string answered in keys)
            {
                // Run without network is a no to the command as it was asked.
                _ = allowed && !withoutNetwork ? _deniedKeys.Remove(answered) : _deniedKeys.Add(answered);
                if (withoutNetwork)
                {
                    _networkDeniedKeys.Add(answered);
                }
                else if (allowed && decision.Network == true)
                {
                    _networkDeniedKeys.Remove(answered);
                }
            }

            if (allowed)
            {
                _allowedByUser.UnionWith(keys);
            }
        }
        else if (decision is { By: PermissionBy.Checker, Checker: CheckedPayload answer })
        {
            _answers++;
            if (answer.Allowed)
            {
                _inARow = 0;
                _networkAllows += answer.Network == true ? 1 : 0;
                return;
            }

            _inARow++;
            _refusals++;
            _networkRefused |= answer.Network == true;
            _refused.Add(new CheckerRefusal(command is null ? string.Empty : CommandRules.ForDisplay(command), answer.Reason));
            if (decision.CommandKey is string key)
            {
                _refusedKeys.Add(key);
            }
        }
    }

    /// <summary>
    /// The totals begin again with any answer of the user's. What was refused, and how many in a row, only with an allow or a message: after a Deny the agent could
    /// otherwise go on asking for the same. A command the user said no to is not among them: neither a message nor another command's allow gives that to the checker.
    /// </summary>
    private void UserAnswered(bool allowed)
    {
        (_refusals, _answers, _networkAllows) = (0, 0, 0);
        if (allowed)
        {
            _inARow = 0;
            (_networkRefused, _networkDenied) = (false, false);
            _refusedKeys.Clear();
            _refused.Clear();
        }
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
