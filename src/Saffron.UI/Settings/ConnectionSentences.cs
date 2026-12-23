using System.Globalization;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

/// <summary>
/// The Connections page's words (Connections.dc.html; feature 0040). What the frame writes is the frame's; the rest is provisional, with its
/// question's number. What a value can reach and what an allowed folder risks are the engine's: <see cref="ConnectionWords"/>.
/// </summary>
public static class ConnectionSentences
{
    public const string Subtitle = "MCP servers your agents can reach. An agent gets only the ones you give it.";
    public const string AddConnection = "Add connection";

    /// <summary>The frame's footer, with the user's file named as it is shown.</summary>
    public const string Footer = "Saved in ~/.saffron/connections.yml without secrets. Tokens stay in the system keychain. Other tools' MCP settings are not read.";
    public const string Servers = "MCP servers";

    // DQ-316: a connection's state, in words.
    public const string Running = "Running";
    public const string NotRunning = "Not running";
    public const string Starting = "Starting";
    public const string NeedsValue = "Needs a value";
    public const string NeedsAnswer = "Needs your answer";
    public const string Failed = "Can't be used";
    public const string NeedsValueReason = "It can start once each value below is there and you have said it may have it.";
    public const string NeedsUnlock = "Saffron can't tell whether its values are there until your keychain can be asked.";

    // DQ-317: the page when there is nothing to show, and what stops all of it.
    public const string Reading = "Reading your connections…";
    public const string CouldNotRead = "Couldn't read your connections.";
    public const string ReadAgainName = "Try again: your connections";
    public const string NoneTitle = "No connections yet";
    public const string NoneText = "Add a local MCP server. Saffron starts it so that you can see its tools, and no agent can use it until you say so.";
    public const string CannotRun = "Connections don't run on this system yet. You can set them up here, but nothing is started.";

    // DQ-318: a file with a mistake, or a form Saffron doesn't change.
    public const string OpenFile = "Open the file";
    public const string OpenFileName = "Open the connections file";
    public const string FileHeld = "Until it is right nothing in this file can be changed here.";

    // DQ-319: adding one.
    public const string AddTitle = "Add a connection";
    public const string AddText = "Saffron runs this program as you, outside the sandbox. It starts now, so that its tools can be listed. No agent has it until you pick one.";
    public const string NameLabel = "Name";
    public const string NameHint = "Lower-case letters, digits and hyphens, at most 32.";
    public const string CommandLabel = "Command";
    public const string ArgumentsLabel = "Arguments";
    public const string ArgumentsHint = "One on each line, without quotes. Empty lines are left out. Put no key here: it goes under Environment, once this is added.";

    /// <summary>Under the arguments of a connection that is there (DQ-329).</summary>
    public const string ArgumentsHere = "One on each line, without quotes. Put no key here: it goes under Environment.";
    public const string AddAndStart = "Add and start";
    public const string Cancel = "Cancel";
    public const string NameField = "Name of the connection";
    public const string CommandField = "Command of the connection";
    public const string ArgumentsField = "Arguments of the connection, one on each line";
    public const string CancelAdd = "Cancel adding a connection";
    public const string NameMissing = "Enter a name first.";
    public const string CommandMissing = "Enter a command first.";

    // DQ-320: start, restart, remove, and what each cuts off.
    public const string Start = "Start";
    public const string Restart = "Restart";
    public const string Remove = "Remove";
    public const string RestartBody = " has a call running. Restarting cuts it off, and it may have taken effect already.";
    public const string RestartAnyway = "Cut off and restart";
    public const string RemoveBody = " goes out of your connections file. Its server ends, and its values are deleted from your keychain. This can't be undone.";
    public const string CutsOff = "A call is running in it now and is cut off.";

    // DQ-321: another command.
    public const string Save = "Save";
    public const string CommandChangeText = "It is another program then: its server ends, each tool on Allow asks once before that counts again, its values wait until you say it may have them, and a project's folder has to be allowed again.";
    public const string CommandHeld = "This command can't be shown here exactly as it is, so it is changed in the file.";
    public const string CommandReplaced = "The command was changed in the file. This is how it is now.";

    // DQ-322: values.
    public const string Environment = "Environment";
    public const string NoValues = "It is given no values.";

    /// <summary>The frame's.</summary>
    public const string ValueKept = "value kept in your system keychain";
    public const string ValueMissing = "no value yet";
    public const string ValueForAnother = "kept, but entered for another command";
    public const string ValueUnknown = "the keychain can't be asked now";
    public const string Replace = "Replace";
    public const string Enter = "Enter a value";
    public const string Delete = "Delete";
    public const string AddValue = "Add a value";
    public const string ValueNameLabel = "Name of the variable";
    public const string ValueLabel = "Value";
    public const string ReplaceText = "A call that is running finishes with the old value. Delete or Restart ends it at once.";
    public const string UseKept = "Use the kept values";
    public const string UseKeptText = "You entered these for the command as it was. Use the kept values only if you trust the command as it is now.";
    public const string ValueNameMissing = "Enter the variable's name first.";
    public const string ValueTextMissing = "Enter a value first.";
    public const string ValueCleared = "For your safety the field was emptied: enter the value again.";
    public const string DeleteValueTitle = "Delete this value?";
    public const string DeleteValueBody = " is deleted from your keychain. A server that has it ends at once, with any call that runs in it.";

    // DQ-323: project folders.
    public const string FoldersTitle = "Project folders";
    public const string FolderRefused = "It wasn't started, because it is given a folder where agents can change files without asking.";
    public const string FoldersAllowed = "You allowed it to be given:";
    public const string Allow = "Allow";
    public const string TakeBack = "Take back";

    // DQ-324: tools. The title is the frame's.
    public const string ToolsTitle = "Tools it offers";

    /// <summary>A heading as the frame draws it, in capitals; its accessible name is the words.</summary>
    public static string ToolsHeading { get; } = ToolsTitle.ToUpperInvariant();
    public const string ToolsFromOutside = "Names and descriptions are the server's own words.";
    public const string ToolsNotListed = "The tools are listed once it has started.";
    public const string NoTools = "It offers no tools.";
    public const string NoLongerOffered = "The server doesn't offer this tool now.";
    public const string NoDescription = "The server doesn't describe it.";
    public const string MoreTools = "It has more tools than Saffron lists.";
    public const string Off = "Off";
    public const string AskMe = "Ask me";
    public const string AllowMeans = "Allow: agents that have this connection use the tool without asking you. Better not for a tool that writes files, runs commands or sends things.";
    public const string ShowLess = "Show less";

    // DQ-325: agents. The title is the frame's.
    public const string AgentsTitle = "Agents that can use it";
    public static string AgentsHeading { get; } = AgentsTitle.ToUpperInvariant();
    public const string NoAgents = "No agent has it yet.";
    public const string AddAgent = "Add";
    public const string AgentsMenu = "Agents";
    public const string AgentsUnread = "Couldn't read the agents.";
    public const string SaffronsOwn = "Saffron's own";
    public const string ShipsWithSaffron = "Ships with Saffron";
    public const string Yours = "Yours, for every project";

    // DQ-326: values nothing uses, and the keychain.
    public const string LeftoversTitle = "Kept values nothing uses";
    public const string LeftoversText = "Their connection is gone, or they couldn't be deleted.";
    public const string KeychainLocked = "Your keychain is locked, so Saffron can't tell which values are there.";
    public const string KeychainUnsupported = "Keeping values isn't built for this operating system yet.";
    public const string KeychainUnreachable = "Saffron can't reach a system keychain on this computer, so it can't keep values. Start a Secret Service provider such as GNOME Keyring or KWallet, then try again.";
    public const string Unlock = "Unlock";
    public const string TryAgain = "Try again";

    // DQ-327: a change that didn't happen.
    public const string FileChanged = "The connections file changed after it was shown, so nothing was done. This is how it is now.";
    public const string Gone = "That is no longer there, so nothing was done.";
    public const string NotDone = "That couldn't be done.";

    public static string StateOf(ConnectionRunState state) => state switch
    {
        ConnectionRunState.NotRunning => NotRunning,
        ConnectionRunState.Starting => Starting,
        ConnectionRunState.Running => Running,
        ConnectionRunState.NeedsValue => NeedsValue,
        ConnectionRunState.NeedsAnswer => NeedsAnswer,
        ConnectionRunState.Failed => Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state a connection has."),
    };

    /// <summary>The colour's half of the state; the words are the other.</summary>
    public static StatusMarkKind MarkOf(ConnectionRunState state) => state switch
    {
        ConnectionRunState.NotRunning => StatusMarkKind.Waiting,
        ConnectionRunState.Starting => StatusMarkKind.Working,
        ConnectionRunState.Running => StatusMarkKind.Connected,
        ConnectionRunState.NeedsValue or ConnectionRunState.NeedsAnswer => StatusMarkKind.NeedsYou,
        ConnectionRunState.Failed => StatusMarkKind.Broken,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state a connection has."),
    };

    public static string ValueStateOf(ConnectionValueState state) => state switch
    {
        ConnectionValueState.Missing => ValueMissing,
        ConnectionValueState.Kept => ValueKept,
        ConnectionValueState.ForAnotherCommand => ValueForAnother,
        ConnectionValueState.Unknown => ValueUnknown,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state a value has."),
    };

    public static string KeychainOf(SecretStoreProblem problem) => problem switch
    {
        SecretStoreProblem.None => string.Empty,
        SecretStoreProblem.Locked => KeychainLocked,
        SecretStoreProblem.NotSupportedOnThisPlatform => KeychainUnsupported,
        _ => KeychainUnreachable,
    };

    /// <summary>
    /// An agent of the agent chip's menu, as a connection's file can name it; null for a project's, which this page gives nothing (feature 0040,
    /// stream C). A new origin has to be placed here.
    /// </summary>
    public static ConnectionAgentRef? AgentOf(AgentOrigin origin, string name) => origin switch
    {
        AgentOrigin.BuiltIn => ConnectionAgentRef.Assistant,
        AgentOrigin.Saffron => new ConnectionAgentRef(ConnectionAgentRoot.Saffron, name),
        AgentOrigin.EveryProject => new ConnectionAgentRef(ConnectionAgentRoot.Home, name),
        AgentOrigin.Project => null,
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "Not a place an agent comes from."),
    };

    public static string OriginOf(ConnectionAgentRoot root) => root switch
    {
        ConnectionAgentRoot.Assistant => SaffronsOwn,
        ConnectionAgentRoot.Saffron => ShipsWithSaffron,
        ConnectionAgentRoot.Home => Yours,
        _ => throw new ArgumentOutOfRangeException(nameof(root), root, "Not a place an agent comes from."),
    };

    public static string NameOf(ConnectionAgentRef agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return agent.Root == ConnectionAgentRoot.Assistant ? BuiltInAgent.Name : agent.Name;
    }

    /// <summary>"~/.saffron/connections.yml, line 4, notes: …".</summary>
    public static string FileProblem(string file, ConnectionFileProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        string line = problem.Line is int at ? string.Create(CultureInfo.CurrentCulture, $", line {at}") : string.Empty;
        string connection = problem.Id is null ? string.Empty : $", {problem.Id}";
        return $"{file}{line}{connection}: {problem.Reason}";
    }

    public static string NotOpened(string path) => $"Saffron couldn't open the file. It is {path}";

    public static string LeftOut(int count) => count == 1
        ? "1 more tool can't be used and isn't listed."
        : string.Create(CultureInfo.CurrentCulture, $"{count} more tools can't be used and aren't listed.");

    public static string ShowAll(int characters) => string.Create(CultureInfo.CurrentCulture, $"Show all {characters:N0} characters");

    /// <summary>What the page says of a change: why it wasn't done, or what it left undone; empty when there is nothing to say.</summary>
    public static string Of(ConnectionChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        string said = change.Outcome switch
        {
            ConnectionChangeOutcome.Done => change.Reason ?? string.Empty,
            ConnectionChangeOutcome.FileChanged => FileChanged,
            ConnectionChangeOutcome.Gone => Gone,
            _ => change.Reason ?? NotDone,
        };
        return change.Line is int line ? string.Create(CultureInfo.CurrentCulture, $"Line {line}: {said}") : said;
    }
}
