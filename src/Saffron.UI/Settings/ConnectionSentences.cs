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
    /// <summary>A text of several sentences as one fact on each line (DQ-315). None of them has an address or a name with a full stop and a space in it.</summary>
    internal static IReadOnlyList<string> Points(string text)
    {
        string[] points = text.Split(". ");
        return [.. points.SkipLast(1).Select(point => point + "."), points[^1]];
    }

    public const string Subtitle = "MCP servers your agents can reach. An agent gets only the ones you give it.";
    public const string AddConnection = "Add connection";

    /// <summary>The frame's footer, with the user's file named as it is shown.</summary>
    public const string Footer = "Saved in ~/.saffron/connections.yml. Keys you enter are kept in your keychain, not in this file.";

    // DQ-316: the list's headings, and what stands beside a project's file.
    public const string YourConnections = "Yours";
    public const string ProjectPlace = ".saffron/";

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
    public const string NoneText = "Add an MCP server: a program on this computer or a server on the web. Saffron starts it or connects to it so that you can see its tools, and no agent can use it until you say so.";
    public const string WaitingTitle = "A project's file needs your answer";
    public const string WaitingText = "Choose it in the list to see what it asks for.";
    public const string UnusableTitle = "A project's file can't be used";
    public const string UnusableText = "Choose it in the list to see why.";
    public const string CannotRun = "Connections don't run on this system yet. You can set them up here, but nothing is started.";

    // DQ-318: a file with a mistake, or a form Saffron doesn't change.
    public const string OpenFile = "Open the file";
    public const string OpenFileName = "Open the connections file";
    public const string FileHeld = "Nothing in this file can be changed here until it is right.";

    // DQ-319: adding one.
    public const string AddTitle = "Add a connection";
    public const string AddText = "Saffron runs this program as you, outside the sandbox. It starts now, so that its tools can be listed. No agent has it until you pick one.";
    public const string NameLabel = "Name";
    public const string NameHint = "Lower-case letters, digits and hyphens, at most 32.";
    public const string CommandLabel = "Command";
    public const string ArgumentsLabel = "Arguments";
    public const string ArgumentsHint = "One on each line, without quotes. Put no key here: add it as a value below.";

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

    // DQ-345: a whole command line in Command (issue #86).
    public const string LineFound = "This is a whole command line. Split it?";
    public const string LineProgram = "program";
    public const string NameExample = "notes";
    public const string CommandExample = "npx -y @squirrelnotes.app/mcp";
    public const string SplitIt = "Split it";
    public const string PutItBack = "Put it back";
    public const string SplitName = "Split the command line into the command and its arguments";
    public const string PutBackName = "Put the command line back as it was typed";
    public const string LineSplit = "The program is in Command now, and its arguments are in Arguments. Nothing is saved yet.";
    public const string SplitFirst = "Split the command line first, or put it back and change it.";
    public const string SplitOrChange = "Split the command line first, or change it.";
    public const string NotAProgram = "Saffron can't use this command as it is. Enter the program alone and put its arguments under Arguments. If it is one program with a space in its path, that file isn't there: install it first, or write the connection in the file by hand.";

    // DQ-346: a line that isn't understood.
    public const string LineNotSplit = "Saffron can't split this line.";

    internal static string LineProblem(CommandLineProblem problem, string sign) => problem switch
    {
        CommandLineProblem.Sign => $"Saffron can't split this line: it has a sign that only a shell understands: {sign}",
        CommandLineProblem.Open => "Saffron can't split this line: a quote isn't closed, or it ends in a backslash.",
        CommandLineProblem.TooLong => "Saffron can't split this line: it is too long.",
        _ => "Saffron can't split this line: an argument is empty or has a line break. That can be written in the file by hand.",
    };

    // DQ-347: a setting among the arguments.
    public const string KeepInKeychain = "Keep it in the keychain";
    public const string LeaveIt = "Leave it as an argument";
    public const string TakeItOut = "Take it out";
    public const string QuotesLeftOut = "The quotes around it are left out.";
    /// <summary>Beside Split it, while a setting of the line waits: the first of them.</summary>
    public static string ChooseBefore(string name) => $"Choose what to do with {name} first.";

    public const string ChooseFirst = "Choose first what to do with each setting.";
    public const string SettingsWentWithLine = "The settings that were taken out of the line before went with it.";
    public const string SettingsFound = "Something looks like a setting for the server. It was taken out of the text, and waits for your answer.";

    public const string SettingFound = "Looks like a setting. Left as an argument, it is saved in your connections file as plain text. If it is a key, keep it in the keychain.";

    public const string SettingInFront = "Looks like a setting for the server. Keep it in the keychain, or take it out if the server doesn't need it.";

    /// <summary>What a reader that doesn't see the name over a setting's sentence is told.</summary>
    public static string SettingSaid(string name, string text) => $"{name}: {text}";

    // One further on in an argument, which goes or stays as a whole.
    public static string SettingFurtherOn(IReadOnlyList<string> names) => names is [string name]
        ? $"{name} looks like a setting for the server, further on in an argument. As an argument it is saved in your connections file as plain text. If it is a key, take it out."
        : $"{Together(names)} look like settings for the server, in one argument. As an argument they are saved in your connections file as plain text. If one of them is a key, take them out.";

    public static string SettingsInFront(IReadOnlyList<string> names) => $"{Together(names)} {(names is [_] ? "looks like a setting" : "look like settings")} for the server, in one word. Take it out, and add as a value what the server needs.";

    internal static string Together(IReadOnlyList<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";

    public const string SpacesInValue = "Its value has spaces in it.";

    public const string FurtherOnInArgument = "The whole line is left or taken out. Paste a whole command line into Command, where Saffron can split it.";
    public const string FurtherOnInWord = "The whole argument is left or taken out.";

    public static string OptionStays(string option) => $"{option}, before it, stays as an argument.";

    // DQ-348: one Saffron gives no value of.
    /// <param name="canLeave">It can stand as an argument; before a program it can't.</param>
    public static string RefusedSetting(bool canLeave) => "A name that can change how programs load or whom they talk to, so Saffron gives a server no value of it. "
        + (canLeave ? "Left as an argument, it is saved in your connections file as plain text. If it is a key, take it out." : "Take it out.");

    // DQ-349: values that come with a command.
    public const string TwoOfOneName = "There are two values of one name. Take one out.";
    public const string NotAdded = "The connection wasn't added, and no value was kept. Enter the values again.";
    public const string NotSavedValues = "The command wasn't changed, and no new value was kept. Enter the new values again.";
    public const string ValueLeft = "Nothing was changed. A value that was kept couldn't be deleted again: it is listed under Left over. Enter the values again.";
    public const string ValuesEmptied = "The values were emptied when you left the form. Enter them again.";
    public const string AddFormValueName = "Add a value for the server";
    public const string ValueHidden = "Its value, hidden";

    // DQ-350: a program that wasn't found.
    public const string LookedFor = "The program wasn't found. Saffron looked for ";
    public const string LookedForInPath = " in the folders of the PATH it was started with, which on a desktop can be other ones than in a terminal.";

    // DQ-351: one that could be used.
    public const string FoundElsewhere = "There is one here: ";
    public const string UseThisProgram = "Use this program";
    public const string UseChangesCommand = "Using it changes the command. Values you entered wait until you press Use the kept values, and nothing is started.";

    // DQ-352: settings that are in the file already.
    public const string PlainSettingsText = "These settings are in your connections file as plain text.";
    public const string PlainSettingsOfProject = "These settings are in the project's file as plain text, where everyone who has the project can read them.";
    public const string MoveIt = "Move it to the keychain";
    public const string MoveAll = "Move all of them to the keychain";
    public const string MoveChangesCommand = "Moving one changes the command: the connection's other values wait until you press Use the kept values, a tool on Allow asks once more, and a project's folder has to be allowed again.";
    public const string SettingTwice = "It is there twice.";
    public const string SettingRefused = "Saffron gives a server no value of this name.";
    public const string SettingInArgument = "It is further on in an argument, so Saffron can't move it.";
    public const string SettingInLine = "It is in the command itself.";
    public const string CommandIsALine = "The saved command is a whole command line.";
    public const string ShowParts = "Show its parts";

    public const string SettingListed = "There is a value of this name already. To change it, press Replace there.";

    public static string ListedSetting(string name) => $"{name} looks like a setting for the server. {SettingListed} As an argument it is saved in your connections file as plain text.";

    // DQ-353: what was in the file before.
    public const string Moved = "It is in the keychain now. The page says what to do about its old value.";

    /// <param name="moved">The names whose values are in the keychain now.</param>
    /// <param name="gone">All that went out of the file.</param>
    public static string OldValue(IReadOnlyList<string> moved, IReadOnlyList<string> gone)
    {
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(gone);
        string first = moved.Count == 0 ? string.Empty : $"{Together(moved)} {(moved.Count == 1 ? "is" : "are")} in the keychain now. ";
        return first + (moved.Count == 0 || moved.Count < gone.Count ? $"Replace the old {Together(gone)}." : gone.Count == 1 ? "Replace the old one." : "Replace the old ones.");
    }

    public static string ReplaceOld(string name) => $"Replace {name}";

    public static string OldValueText(int count) =>
        $"{(count == 1 ? "Its old value was" : "Their old values were")} in a plain file, and while the server ran, other programs and other accounts on this computer could see {(count == 1 ? "it" : "them")}. Backups and older copies of the file may still have {(count == 1 ? "it" : "them")}.";

    public static IReadOnlyList<string> OldValueSteps { get; } = ["Make a new one at the service it is for.", "Turn the old one off there.", "Enter the new one here."];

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
    public const string CommandChangeText = "Saving this makes it another program:";
    public static IReadOnlyList<string> CommandChangePoints { get; } =
    [
        "Its server ends.",
        "Each tool on Allow asks once before that counts again.",
        "Its values wait until you say it may have them.",
        "A project's folder has to be allowed again.",
    ];
    public const string CommandHeld = "This command can't be shown here exactly as it is, so it is changed in the file.";
    public const string CommandReplaced = "The command was changed in the file. This is how it is now.";

    // DQ-322: values.
    public const string Environment = "Environment";
    public const string NoValues = "It is given no values.";

    /// <summary>The frame's.</summary>
    public const string ValueKept = "value kept in your system keychain";
    public const string ValueMissing = "no value yet";
    public const string ValueForAnotherPlace = "kept, but entered for another server; enter it again";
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
    public const string UseKeptText = "Use the kept values only if you trust it.";
    public const string ValueNameMissing = "Enter the variable's name first.";
    public const string ValueTextMissing = "Enter a value first.";
    public const string ValueCleared = "For your safety the field was emptied: enter the value again.";
    public const string DeleteValueTitle = "Delete this value?";
    public const string DeleteValueBody = " is deleted from your keychain. A server that has it ends at once, with any call that runs in it.";

    // DQ-372: a web server's state, and its buttons (feature 0042, AC-22).
    public const string Connected = "Connected";
    public const string NotConnected = "Not connected";
    public const string Connecting = "Connecting";
    public const string NeedsKey = "Needs a key";
    public const string NeedsKeyReason = "It can connect once each key below is there and you have said it may be sent there.";
    public const string Connect = "Connect";
    public const string Reconnect = "Reconnect";
    public const string ReconnectBody = " has a call running. Reconnecting cuts it off, and it may have taken effect already.";
    public const string ReconnectAnyway = "Cut off and reconnect";
    public const string RemoveWebBody = " goes out of your connections file. Saffron's connection to it ends, and its keys are deleted from your keychain. This can't be undone.";
    public const string ToolsNotListedYet = "The tools are listed once it has connected.";

    // DQ-375: one in the Add form.
    public const string CommandHint = "Paste the whole line if that is what you have: Saffron splits it.";
    public const string NotSplitWhatNow = "Enter the program here and put its arguments under Arguments.";
    public const string FormValuesHint = "Keys go here. The server gets each one when it starts.";
    public static string EnvironmentHeading { get; } = Environment.ToUpperInvariant();
    public static string KeysHeading { get; } = KeysTitle.ToUpperInvariant();
    public const string AddWebText = "Saffron connects to this server now, so that its tools can be listed. No agent has it until you pick one. The site sees your IP address and when Saffron connects.";
    public const string AddAndConnect = "Add and connect";
    public const string TransportLabel = "Transport";
    public const string Stdio = "stdio";
    public const string Http = "http";
    public const string StdioName = "stdio, a program on this computer";
    public const string HttpName = "http, a server on the web";
    public const string Selected = ", selected";
    public const string AddressForm = "Put no key in it: the address is saved as plain text, and Saffron doesn't recognise a key in its path.";
    public const string AddressFieldName = "Address of the connection";

    // DQ-373: its address.
    public const string AddressLabel = "Address";
    public const string AddressMissing = "Enter an address first.";
    public const string AddressHere = "Put no key in it: the address is saved as plain text, and Saffron doesn't recognise a key in its path. A key goes under Keys.";
    public const string AddressChangeText = "Saving this makes it another server:";
    public static IReadOnlyList<string> AddressChangePoints { get; } =
    [
        "Saffron's connection to the old address ends.",
        "Each tool on Allow asks once before that counts again.",
        "Its keys aren't sent there. At the same site they wait until you say so; anywhere else you enter them again.",
    ];

    /// <summary>By the user's own change of address: a key is entered for the one that was beside the field.</summary>
    public const string KeyEntryClosed = "The address has changed, so the key you were entering wasn't saved. Enter it again if it is for the new address.";

    public const string AddressReplaced = "The address was changed in the file. This is how it is now.";
    public const string AddressUsed = "Saffron uses it in this form:";
    public const string OnThisComputer = "This address is on this computer. Whatever program listens on that port gets the calls.";
    public const string NoKeyOverHttp = "A connection over http is sent no key. A local program that needs a key can be added as a command.";

    public const string SiteIs = "The site is ";
    public const string WhichReadsAs = ", which reads as ";
    public const string LookClosely = ". Look closely: its letters can look like others.";
    public static string HostReadsAs(string host, string readable) => SiteIs + host + WhichReadsAs + readable + LookClosely;

    // DQ-374: its keys.
    public const string KeysTitle = "Keys";
    public const string NoKeys = "It is sent no key.";
    public const string AddKey = "Add a key";
    public const string AddFormKeyName = "Add a key for the server";
    public const string EnterKey = "Enter a key";
    public const string HeaderLabel = "Header";
    public const string KeyLabel = "Key";
    public const string HeaderMissing = "Enter the header's name first.";
    public const string KeyMissing = "Enter a key first.";
    public const string KeyNotThere = "no key yet";
    public const string KeyKept = "key kept in your system keychain";
    public const string KeyForAnotherAddress = "kept, but entered for another address of this site";
    public const string EnteredFor = "Before";
    public const string UseKeptKeys = "Use the kept keys";
    public const string UseKeptKeysText = "Then they are sent to the address it has now.";
    public const string ReplaceKeyText = "A call that is running finishes with the old key. Delete or Reconnect ends it at once.";
    public const string SentAsBearer = "It will be sent as the word Bearer and the key.";
    public const string SentAsTyped = "It will be sent as you typed it.";

    public const string NotAHeader = "A header's name has letters, digits and hyphens and no space, at most 64.";
    public const string RefusedHeader = "Saffron sets that header itself, or a server can't be sent it, so it can't hold a key.";
    public const string TwoOfOneHeader = "There are two keys in one header. Take one out.";
    public const string KeysNotAdded = "The connection wasn't added, and no key was kept. Enter the keys again.";
    public const string KeyLeft = "Nothing was changed. A key that was kept couldn't be deleted again: it is listed under Left over. Enter the keys again.";
    public const string KeysEmptied = "The keys were emptied when you left the form. Enter them again.";
    public const string KeysHint = "Leave it empty if the server needs none.";
    public const string ThisServer = "this server";

    /// <summary>In which form what is typed for a header will be sent (AC-16). Said for <c>Authorization</c> alone: any other is sent as it is typed.</summary>
    internal static string SentAs(string header, string typed) =>
        typed.AsSpan().Trim().IsEmpty || !string.Equals(header, ConnectionHeaderNames.Authorization, StringComparison.OrdinalIgnoreCase) ? string.Empty
        : HeaderValue.OfTyped(header, new SecretText(typed)).Form == HeaderValueForm.Bearer ? SentAsBearer : SentAsTyped;

    /// <summary>Over the old and the new address, before the kept keys go to it (AC-15).</summary>
    public static string KeysKeptFor(string called) => $"Keys marked so were entered when {called} had another address. Both are whole here:";

    // DQ-376: a web server in a project's file.
    public const string SiteLabel = "Site";
    public const string ReadsAsLabel = "Reads as";
    public const string BecameWeb = "This was a program when you accepted it, and is a web server now.";
    public const string BecameProgram = "This was a web server when you accepted it, and is a program now.";
    public const string KeyAskedIn = "It asks for a key in ";
    public const string KeyAskedText = ". The one you enter is sent to this site.";
    public const string KeysAsked = "It asks for a key in each of these headers. Each one you enter is sent to this site:";
    public const string KeptForAnotherAddress = "You entered keys for this name when it was something else. Accept doesn't send them to this site: you enter them again on its own page.";

    // DQ-377: Import a config.
    public const string ImportConfig = "Import a config";
    public const string ImportByAgents = "This file is where agents can write, so an agent could have written it. Read each server as if someone else had sent it to you.";
    public const string ImportText = "Choose the servers to add. Nothing is started or contacted, and no agent has them. Saffron changes nothing in this file, so a key that is in it stays there.";
    public const string ImportRisk = "A program you add runs as you, outside the sandbox, once you start it or an agent you gave it to needs it.";
    public const string ImportKeys = "Saffron hides what can have a key in it, sometimes with other words: press Show to see all of it. It can't recognise every key, so look at each command before you add it.";
    public const string CancelImportName = "Cancel importing";
    public const string AddThis = "Add";
    public const string IdHere = "Name in Saffron";
    public const string AsCommand = "As a command";
    public const string AsWebServer = "As a web server";
    public const string TwoFormsText = "This command only reaches a web server. Saffron can connect to it itself, without the command.";
    public const string FormLabel = "Add it";
    public const string OtherFormWorks = "It can be added as a web server.";
    public const string FromTheFile = "from the file, not shown";
    public const string NeededStill = "not in the file: you enter it after";
    public const string UnusableValue = "can't be used: you enter it after";
    public const string HiddenPart = "hidden";
    public const string FilledFromLabel = "From";
    public const string SentInThisHeader = "sent to the site in this header";
    public const string ShowIt = "Show";
    public const string HideIt = "Hide";
    public const string ShowRest = "Show the rest";
    public const string RestText = "There is more of it. It can be chosen once all of it is shown.";
    public const string AddAsItIs = "Add it as it is";
    public const string CommandAsItIs = "Added as it is, what isn't kept in the keychain, a key included, is in your connections file as plain text. Other programs and other accounts on this computer can read it while the server runs.";
    public const string AddressAsItIs = "What is hidden in the address is then in your connections file as plain text, a key included, where other programs of yours can read it.";
    public const string KeyToDecide = "A part of it is hidden, as it can have a key in it. Say what to do with it first.";
    public const string TwoOfOneId = "Another one you chose has this name.";
    public const string NothingAdded = "Nothing was added.";
    public const string ImportedWithoutValues = "The connections were added, but your keychain didn't take their values. Enter them on each connection's page.";
    public const string ImportedWithoutDatabase = "The connections were added, but Saffron's database stopped taking changes, so not all their values were kept. Start Saffron again, then enter them on each connection's page.";

    /// <summary>Before the file's name, which is set apart from it.</summary>
    public const string ImportFrom = "Import from";

    public static string ImportTitle(string file) => $"Import from {file}";

    public static string NotImported(string reason, int? line) => (line is int at ? string.Create(CultureInfo.CurrentCulture, $"Line {at:N0}: ") : string.Empty) + $"{reason} Nothing was imported.";

    public static string ServersListed(int count) => count == 1 ? "1 server is listed, and not chosen." : string.Create(CultureInfo.CurrentCulture, $"{count:N0} servers are listed, and none is chosen.");

    public static string ShowMoreServers(int count) => string.Create(CultureInfo.CurrentCulture, $"Show {count:N0} more");

    public static string ChosenOf(int count, int all, int room) => string.Create(CultureInfo.CurrentCulture, $"{count:N0} of {all:N0} chosen. Room for {Math.Max(0, room - count):N0} more.");

    public static string AddChosen(int count) => count switch
    {
        0 => "Add connections",
        1 => "Add 1 connection",
        _ => string.Create(CultureInfo.CurrentCulture, $"Add {count:N0} connections"),
    };

    public static string RoomFor(int room, int chosen) => string.Create(CultureInfo.CurrentCulture, $"Your connections file has room for {room:N0} more, and {chosen:N0} are chosen.");

    // AC-47: as the question about a project's file, in which "this file stays the same" is of that file.
    public const string ImportFetchesThis = "It fetches this from the network when it starts, and runs it. Whoever publishes it can change what it does later, and Saffron wouldn't ask you.";
    public const string ImportFetchesUnknown = "It fetches code from the network when it starts, and runs it. Saffron can't tell what is fetched. That can change later, and Saffron wouldn't ask you.";

    public const string ImportFixedVersion = FixedVersionText + " Saffron wouldn't ask you then, and a fixed version doesn't mean that it is safe.";

    public static string LeftOutText(IReadOnlyList<string> settings, int more) =>
        $"Left out, as it doesn't count here: {(more == 0 ? Together(settings) : string.Join(", ", settings) + string.Create(CultureInfo.CurrentCulture, $" and {more:N0} more"))}.";

    public static string MoreValues(int count) => count == 1 ? "It has 1 more value." : string.Create(CultureInfo.CurrentCulture, $"It has {count:N0} more values.");

    public static string CutAfter(int characters) => string.Create(CultureInfo.CurrentCulture, $"cut after {characters:N0} characters");

    public const string Undo = "Undo";

    /// <summary>The name of a button that takes back what it did.</summary>
    public static string UndoOf(bool isDone, string what) => isDone ? $"{Undo}: {what}" : what;

    private static string Hidden(string? name) => name ?? "The hidden part";

    public static string CanHaveAKey(string? name) => $"{Hidden(name)} can have a key in it. Say what to do with it first.";

    public static string GoesToKeychain(string? name) => $"{Hidden(name)} goes to your keychain when you add this one.";

    public static string StaysAsItIs(string? name) => $"{Hidden(name)} is added as it is.";

    /// <summary>Who can read a value the list takes in, a point for each fact (review 0003, row 23).</summary>
    public static IReadOnlyList<string> ImportReachPoints { get; } = Points(ConnectionWords.ImportReach);

    public static string OpenConnection(string id) => $"Open {id}";

    /// <summary>What was added, and by name what each needs still (AC-44).</summary>
    public static string ImportedText(IReadOnlyList<(string Id, IReadOnlyList<string> Needs)> added)
    {
        (string before, string name, string after) = ImportedParts(added);
        return before + name + after;
    }

    /// <summary>The same with the name of the one that needs values apart, when it is only one.</summary>
    public static (string Text, string Name, string After) ImportedParts(IReadOnlyList<(string Id, IReadOnlyList<string> Needs)> added)
    {
        string count = added.Count == 1 ? "1 connection was added." : string.Create(CultureInfo.CurrentCulture, $"{added.Count:N0} connections were added.");
        (string Id, IReadOnlyList<string> Needs)[] needing = [.. added.Where(each => each.Needs.Count > 0)];
        string done = $"{count} Nothing was started or contacted.";
        return needing switch
        {
            [] => (done, string.Empty, string.Empty),
            [(string id, IReadOnlyList<string> needs)] => ($"{done} You still have to enter values for ", id, $" ({Together(needs)})."),
            _ => ($"{done} You still have to enter values for {Together([.. needing.Select(each => $"{each.Id} ({Together(each.Needs)})")])}.", string.Empty, string.Empty),
        };
    }

    // DQ-323: project folders.
    public const string FoldersTitle = "Project folders";
    public static string FoldersHeading { get; } = FoldersTitle.ToUpperInvariant();
    public const string FolderRefused = "It wasn't started: it is given ";
    public const string FolderRefusedAfter = ", a folder where agents can change files without asking.";
    public const string AllowFolder = "Allow this folder";
    public const string FoldersAllowed = "You allowed it to be given:";
    public const string Allow = "Allow";
    public const string TakeBack = "Take back";

    // DQ-324: tools. The title is the frame's.
    public const string ToolsTitle = "Tools it offers";

    /// <summary>A heading as the frame draws it, in capitals; its accessible name is the words.</summary>
    public static string ToolsHeading { get; } = ToolsTitle.ToUpperInvariant();
    public const string ToolsFromOutside = "Names and descriptions are the server's own words. " + AllowMeans;
    public const string ToolsNotListed = "The tools are listed once it has started.";
    public const string NoTools = "It offers no tools.";
    public const string NoLongerOffered = "The server doesn't offer this tool now.";
    public const string NoDescription = "The server doesn't describe it.";
    public const string MoreTools = "It has more tools than Saffron lists.";
    public const string Off = "Off";
    public const string AskMe = "Ask me";
    public const string AllowMeans = "Allow means agents that have this connection use the tool without asking you: better not for one that writes files, runs commands or sends things.";
    public const string ShowLess = "Show less";

    // DQ-325: agents. The title is the frame's.
    public const string AgentsTitle = "Agents that can use it";
    public static string AgentsHeading { get; } = AgentsTitle.ToUpperInvariant();
    public const string NoAgents = "No agent has it yet.";
    public const string AddAgent = "Add";
    public const string AgentsMenu = "Agents";
    public const string AgentsUnread = "Couldn't read the agents.";

    // The agent chip's headings (DQ-159, DQ-165).
    public const string BuiltIn = "Built in";
    public const string EveryProject = "Every project";

    // DQ-326, DQ-383: values and sign-ins nothing uses, on a page of their own; and the keychain.
    public const string LeftOver = "Left over";
    public const string LeftOverText = "Their connection is gone, or Saffron couldn't delete them. They are given to nothing.";
    public const string LeftOverNothing = "Nothing is left over any more.";
    public const string LeftOverValues = "Values";
    public const string LeftOverSignIns = "Sign-ins";
    public static string LeftOverValuesHeading { get; } = LeftOverValues.ToUpperInvariant();
    public static string LeftOverSignInsHeading { get; } = LeftOverSignIns.ToUpperInvariant();
    public const string KeychainLocked = "Your keychain is locked, so Saffron can't tell which values are there.";
    public const string KeychainUnsupported = "Keeping values isn't built for this operating system yet.";
    public const string KeychainUnreachable = "Saffron can't reach a system keychain on this computer, so it can't keep values. Start a Secret Service provider such as GNOME Keyring or KWallet, then try again.";
    public const string Unlock = "Unlock";
    public const string TryAgain = "Try again";

    // DQ-327: a change that didn't happen.
    public const string FileChanged = "The connections file changed after it was shown, so nothing was done. This is how it is now.";
    public const string Gone = "That is no longer there, so nothing was done.";
    public const string NotDone = "That couldn't be done.";

    // DQ-331: a project's file that waits for an answer: where it came from, and what the last commit has.
    public const string ProjectFile = "Connections file";
    public const string AskingGit = "Asking git whether the last commit has this content…";
    public const string CommitUnknown = "Saffron can't tell whether the project's last commit has this content.";
    public const string CommitSame = "The project's last commit has exactly this content. That doesn't say who wrote it, or that it is safe.";
    public const string CommitDifferent = "The project's last commit doesn't have this content: it was written or changed since.";
    public const string AcceptStartsNothing = "Accept starts nothing. A connection starts when you press Start, or when an agent you gave it to needs it.";
    public const string AcceptContactsNothing = "Accept contacts nothing. Saffron connects when you press Connect, or when an agent you gave it to needs it.";
    public const string AcceptDoesNothingYet = "Accept starts and contacts nothing. That happens when you press Start or Connect, or when an agent you gave the connection to needs it.";
    public const string Accept = "Accept";
    public const string NotNow = "Not now";
    public const string Accepted = "The file is accepted. Nothing was started or contacted.";

    // DQ-332: what a command runs. Each that holds is said, all with the same mark.
    public const string FetchesThis = "It fetches this from the network when it starts, and runs it. Whoever publishes it can change what it does later. This file stays the same then, so Saffron wouldn't ask you again.";
    public const string FetchesUnknown = "It fetches code from the network when it starts, and runs it. Saffron can't tell what is fetched. That can change later while this file stays the same, so Saffron wouldn't ask you again.";
    public const string FetchesFixed = "It fetches this from the network when it starts, and runs it: ";

    /// <summary>After a package and its version. It promises nothing more.</summary>
    public const string FixedVersionText = ". What that package fetches when it runs can still change.";
    public const string HasCode = "It runs code that is written in the command itself.";
    public const string CannotTell = "Saffron can't tell what this program runs, so there can be more than is said here.";
    public const string PackageLabel = "Package";

    // DQ-333: what else there is to see in it.
    public const string NameOnly = "The command is a name only. Looked for on your PATH, it is this program now:";
    public const string FoundLabel = "Found at";
    public const string NotFound = "The command is a name only, and no program of that name was found on your PATH.";
    public const string LettersText = "Look closely: these characters are outside plain ASCII, and can look like others.";
    public const string NotCompared = "Your own connections file can't be read whole, so Saffron couldn't compare these names with yours.";
    public const string ValuesAsked = "It asks for these values. Each one you enter is given to this program:";
    public const string ValueWord = "Name";
    public const string KeptForAnother = "You entered values for this name when it ran something else. Accept doesn't give them to this program: you are asked about that on its own page.";
    public const string EmptyArgument = "(empty)";

    // DQ-334: what changed since the content that was accepted before.
    public const string ChangedSince = "You accepted this file before, and it has changed since. What it lists now needs a new answer, and runs only after that.";
    public const string TagNew = "New";
    public const string TagSame = "As you accepted it";
    public const string TagChanged = "Changed";
    public const string Now = "Now";
    public const string Before = "Before, as you accepted it";
    public const string WordNew = "new";
    public const string WordGone = "gone";
    public const string ShowNow = "Show what it says now";

    /// <param name="wasShown">The user could answer an earlier question of this file, since the page was opened.</param>
    public static string WithheldText(int changes, bool wasShown)
    {
        string said = (wasShown, changes) switch
        {
            (true, < 2) => "This is new since you last looked.",
            (true, _) => string.Create(CultureInfo.CurrentCulture, $"This has changed {changes:N0} times since you last looked."),
            (false, < 2) => "This hasn't been shown since you opened the page.",
            (false, 2) => "This hasn't been shown since you opened the page, and has changed once meanwhile.",
            _ => string.Create(CultureInfo.CurrentCulture, $"This hasn't been shown since you opened the page, and has changed {changes - 1:N0} times meanwhile."),
        };
        return said + " See what it says now before you answer.";
    }

    // DQ-336: a project's file that has its answer, can't be used, or is gone.
    public const string InUse = "In use";
    public const string FileGone = "Gone";
    public const string AcceptedText = "You accepted this file as it is. If it changes, what runs from it ends at once and Saffron asks you again.";
    public const string ProblemText = "Until it is right nothing in this file is used.";
    public const string GoneText = "The file isn't there any more, or lists nothing. If the same content comes back, Saffron uses it without asking again.";
    public const string NeverUsedGoneText = "The file isn't there any more, or lists nothing.";
    public const string StopUsing = "Stop using this file";
    public const string StopUsingTitle = "Stop using this file?";
    public const string StopUsingIt = "Stop using it";

    public static string StopUsingBody(string project) =>
        $"Every connection of {project}'s file ends, with any call that runs in it. Saffron forgets that you accepted the file, and the tools, agents and folders you set for it.";
    public const string DeleteValuesToo = "Delete its kept values too";
    public const string DeleteValuesDetail = "Otherwise they stay in your keychain, are given to nothing, and are listed under Left over.";
    public const string WaitsAgain = "It changed since you accepted it.";

    // DQ-337: a project's connection.
    public const string CommandIsTheProjects = "Only the project's file can change this.";

    // DQ-338: a project's agents.
    public const string ProjectAgentWarning = "The project can rewrite this agent at any time. Every call it makes asks you.";
    public const string ProjectAgentsText = "A project's agent has it. The project can rewrite that agent at any time, so every call it makes asks you, a tool on Allow too.";

    /// <summary>DQ-339: said once a project is off the list and the keychain kept a value of it.</summary>
    public static Controls.DialogRequest ValuesLeftDialog() => new(
        ValuesLeftTitle, [new Controls.DialogRun(ValuesLeftText)], [], [new Controls.DialogButton(Close, Controls.DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0);

    // DQ-339: a project that was removed, with a value of it left.
    public const string ValuesLeftTitle = "The project was removed";
    public const string ValuesLeftText = "Some of its connections' values are still in your keychain, given to nothing. You can delete them in Settings › Connections, under Left over.";
    public const string Close = "Close";

    /// <summary>"From the project website"; without its name when nobody knows it any more.</summary>
    public static string FromProject(string? name) => name is null ? "From a project" : $"From the project {name}";

    /// <summary>After the heading of a project's file.</summary>
    public static string OfTheProject(string project) => $"from the project {project}";

    /// <summary>"Project · website", over what is a project's in a list; without its name when nobody knows it any more.</summary>
    /// <summary>DQ-412: over a project's connections, before its name.</summary>
    public const string ProjectWord = "Project";

    public static string ProjectHeading(string? name) => name is null ? "A project" : $"{ProjectWord} · {name}";

    /// <summary>A connection as every control and message names it: a project's says whose it is (AC-22).</summary>
    public static string Called(ConnectionRef connection, string? projectName)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.IsUsers || projectName is not null ? ConnectionWords.Named(connection.Id, projectName) : $"{connection.Id}, from a project";
    }

    public static string FileOf(string project) => $"{ProjectFile} of the project {project}";

    /// <summary>Where the file came from and what an answer would have it run (AC-19).</summary>
    public static string CameFrom(string project, int programs, int servers)
    {
        string run = programs == 1 ? "run the program below as you, outside the sandbox"
            : string.Create(CultureInfo.CurrentCulture, $"run the {programs:N0} programs below as you, outside the sandbox");
        string connect = servers == 1 ? "connect to the web server below" : string.Create(CultureInfo.CurrentCulture, $"connect to the {servers:N0} web servers below");
        return $"This file came with the project {project}, or an agent wrote it there. It asks Saffron to {(servers == 0 ? run : programs == 0 ? connect : $"{run}, and to {connect}")}.";
    }

    /// <summary>Of a package named with one exact version (R-095): its name, and the version as the sentence goes on with it.</summary>
    internal static (string Package, string Version) PartsOfFixed(string package)
    {
        int python = package.IndexOf("==", StringComparison.Ordinal);
        int at = python > 0 ? python : package.LastIndexOf('@');
        int after = at + (python > 0 ? 2 : 1);
        return at > 0 && after < package.Length ? (package[..at], $", version {package[after..]}") : (package, ", one fixed version");
    }

    public static string LikeYours(ConnectionLikeness likeness, string? yours) => likeness == ConnectionLikeness.Equal
        ? $"You have a connection named {yours} too. This is another one, and in a thread with both yours is used."
        : $"This name is easily taken for {yours}, a connection of yours. This is another one.";

    public static string IgnoredText(IReadOnlyList<string> keys) => $"The file also sets {string.Join(", ", keys)} for it. Saffron ignores that: you decide it here.";

    public static string RemovedText(IReadOnlyList<string> ids) => $"No longer in the file: {string.Join(", ", ids)}.";

    // DQ-335: how much there is, beside the buttons.
    public static string Counts(int connections, int characters, int lines) =>
        string.Create(CultureInfo.CurrentCulture, $"{Of(connections, "connection")}, {Of(characters, "character")} on {Of(lines, "line")}.");

    private static string Of(int count, string what) => string.Create(CultureInfo.CurrentCulture, $"{count:N0} {what}{(count == 1 ? string.Empty : "s")}");

    public static string TooLong(int characters) => string.Create(
        CultureInfo.CurrentCulture, $"This file has {characters:N0} characters. One of more than {ConnectionQuestion.MostCharacters:N0} can't be accepted, as nobody could read it before the answer, and isn't shown here.");

    public static string ShowMore(int lines) => string.Create(CultureInfo.CurrentCulture, $"Show {(lines == 1 ? "the last line" : $"{lines:N0} more lines")}");

    public static string LinesLeft(int lines) => string.Create(CultureInfo.CurrentCulture, $"{Of(lines, "line")} of this {(lines == 1 ? "is" : "are")} not shown yet. You can accept once all of it is.");

    public static string StateOf(ProjectFileState state) => state switch
    {
        ProjectFileState.Waiting => NeedsAnswer,
        ProjectFileState.Accepted => InUse,
        ProjectFileState.HasProblem => Failed,
        ProjectFileState.Gone => FileGone,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state a project's file has."),
    };

    public static StatusMarkKind MarkOf(ProjectFileState state) => state switch
    {
        ProjectFileState.Waiting => StatusMarkKind.NeedsYou,
        ProjectFileState.HasProblem => StatusMarkKind.Stopped,
        ProjectFileState.Accepted or ProjectFileState.Gone => StatusMarkKind.Waiting,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state a project's file has."),
    };

    public static string CommitOf(CommittedContent content) => content switch
    {
        CommittedContent.Same => CommitSame,
        CommittedContent.Different => CommitDifferent,
        _ => CommitUnknown,
    };

    /// <summary>A program runs; a web server is connected to.</summary>
    public static string StateOf(ConnectionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return SignInSentences.StateOf(row) ?? StateOf(row.State, row.Web is not null);
    }

    private static string StateOf(ConnectionRunState state, bool isWeb) => state switch
    {
        ConnectionRunState.NotRunning => isWeb ? NotConnected : NotRunning,
        ConnectionRunState.Starting => isWeb ? Connecting : Starting,
        ConnectionRunState.Running => isWeb ? Connected : Running,
        ConnectionRunState.NeedsValue => isWeb ? NeedsKey : NeedsValue,
        ConnectionRunState.NeedsAnswer => NeedsAnswer,
        ConnectionRunState.Failed => Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state a connection has."),
    };

    /// <summary>The colour's half of the state; the words are the other.</summary>
    public static StatusMarkKind MarkOf(ConnectionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return SignInSentences.MarkOf(row) ?? MarkOf(row.State);
    }

    public static StatusMarkKind MarkOf(ConnectionRunState state) => state switch
    {
        ConnectionRunState.NotRunning => StatusMarkKind.Waiting,
        ConnectionRunState.Starting => StatusMarkKind.Working,
        ConnectionRunState.Running => StatusMarkKind.Connected,
        ConnectionRunState.NeedsValue or ConnectionRunState.NeedsAnswer => StatusMarkKind.NeedsYou,
        ConnectionRunState.Failed => StatusMarkKind.Stopped,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state a connection has."),
    };

    public static string ValueStateOf(ConnectionValueState state, bool isWeb = false) => state switch
    {
        ConnectionValueState.Missing => isWeb ? KeyNotThere : ValueMissing,
        ConnectionValueState.Kept => isWeb ? KeyKept : ValueKept,
        ConnectionValueState.ForAnotherCommand => isWeb ? KeyForAnotherAddress : ValueForAnother,
        ConnectionValueState.ForAnotherPlace => ValueForAnotherPlace,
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

    /// <summary>An agent of the agent chip's menu, as a connection can be given to it. A new origin has to be placed here.</summary>
    /// <param name="projectId">Whose agents were asked for; null for the Scratchpad's, which has none of a project's.</param>
    public static ConnectionAgentRef? AgentOf(AgentOrigin origin, string name, string? projectId) => origin switch
    {
        AgentOrigin.BuiltIn => ConnectionAgentRef.Assistant,
        AgentOrigin.Saffron => new ConnectionAgentRef(ConnectionAgentRoot.Saffron, name),
        AgentOrigin.EveryProject => new ConnectionAgentRef(ConnectionAgentRoot.Home, name),
        AgentOrigin.Project => projectId is null ? null : new ConnectionAgentRef(ConnectionAgentRoot.Project, name) { ProjectId = projectId },
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "Not a place an agent comes from."),
    };

    /// <param name="projectName">Of <see cref="ConnectionAgentRef.ProjectId"/>, as drawn; null when there is none or it isn't known.</param>
    public static string OriginOf(ConnectionAgentRoot root, string? projectName = null) => root switch
    {
        ConnectionAgentRoot.Assistant or ConnectionAgentRoot.Saffron => BuiltIn,
        ConnectionAgentRoot.Home => EveryProject,
        ConnectionAgentRoot.Project => ProjectHeading(projectName),
        _ => throw new ArgumentOutOfRangeException(nameof(root), root, "Not a place an agent comes from."),
    };

    /// <summary>Over the command as it is now, before the values entered for another go to it (AC-23).</summary>
    public static string KeptFor(string called) => $"Values marked so were entered when {called} was run in another way. It is run like this now:";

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
