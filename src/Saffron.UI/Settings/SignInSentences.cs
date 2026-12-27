using System.Globalization;
using Saffron.Contracts.Connections;
using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

/// <summary>
/// The page's words about signing in to a web server (feature 0043, stream B). All are provisional, each group with its question's number. They promise nothing the
/// engine doesn't: a sign-in that was to be cancelled can have gone through, and an access that was deleted here can count at its service still.
/// </summary>
public static class SignInSentences
{
    // DQ-378: how it stands, in the list and beside the connection's name.
    public const string Needed = "Sign in needed";
    public const string Again = "Sign in again";
    public const string Reading = "Asking how to sign in";
    public const string Asking = "Waiting for your answer";
    public const string Opening = "Opening your browser";
    public const string Waiting = "Waiting for your browser";
    public const string Finishing = "Finishing the sign-in";

    // DQ-379: its part of the connection's page.
    public const string Title = "Sign-in";
    public const string SignedIn = "Signed in";

    /// <summary>As the frame draws a section's heading, in capitals; its accessible name is <see cref="Title"/>.</summary>
    public static string Heading { get; } = Title.ToUpperInvariant();
    public const string NeededText = "This server wants you to sign in.";
    public const string NotAskedForText = "This server hasn't asked for a sign-in.";
    public const string AgainText = "Saffron can't use that access any more.";

    // DQ-389.
    public const string SigningOut = "Signing out waits for your keychain.";

    // Said only while there is a button for it: not during a sign-in.
    public const string AgainToGoOn = "Sign in again to go on.";
    public const string OutToTryAgain = "Press Sign out to try again.";
    public const string ReadingFirst = "When you press the button, Saffron asks this server and the service it names how to sign in, so both are contacted. You then see who gets the access, before your browser opens.";
    public const string ReadingText = "Saffron is asking this server and the service it names how to sign in.";
    public const string AskingText = "Saffron waits for your answer before it opens your browser.";
    public const string OpeningText = "Saffron is opening the sign-in page in your browser.";
    public const string WaitingText = "Sign in on the page in your browser. Saffron waits for five minutes at most, and you can go on with something else here.";
    public const string FinishingText = "Your browser has answered. Saffron is fetching the access.";
    public const string EarlierStays = "The access you have now stays until then.";
    public const string SaidDone = "If the page you signed in on never said that it was done, sign out.";
    public const string OnlyUntilClosed = "Saffron couldn't make sure that this access is kept. When it closes, you have to sign in again.";
    public const string WantsMore = "This server wants more than you allowed. When you sign in again, you see what is new first.";
    public const string DeletedForAddress = "This connection's address is another now, so Saffron deleted the access.";
    public const string UnusedForAddress = "This connection's address is another now, so Saffron no longer uses the access.";
    public const string StillKept = "An access of this connection couldn't be deleted, so it is still in your keychain. Saffron uses it for nothing.";
    public const string SignIn = "Sign in";
    public const string SignOut = "Sign out";
    public const string Answer = "Read and answer";
    public const string Cancel = "Cancel";
    public const string SignOutCutsOff = "Saffron deletes the access here. A call is running in this connection now and is cut off.";
    public const string NotSignedOut = "The access may be used again after Saffron restarts. Press Sign out again.";

    // DQ-380: the dialog before the browser opens.
    public const string OpenBrowser = "Open in browser";
    public const string OwnClientId = "Use my own client id";
    public const string OtherClientId = "Change the client id";
    public const string CannotCheck = "Saffron can't check that the two belong together.";
    public const string CannotCheckAll = "Saffron can't check that they belong together.";
    public const string AsksForListed = "It asks for what is listed here.";
    public const string ConnectionLabel = "Connection";
    public const string PageLabel = "Page that opens";
    public const string SiteLabel = "Server";
    public const string ServiceLabel = "Service";
    public const string LastServiceLabel = "Last service";
    public const string ServiceAddressLabel = "Service's address";
    public const string ThisTimeLabel = "Service this time";
    public const string LastTimeLabel = "Service last time";
    public const string AnotherAtTheSameHost = "Last time you signed in at another service on the same host. Both addresses are below.";
    public const string ReadsAsLabel = "reads as";
    public const string ChosenByProject = "Whoever wrote this project chose this server. It can use this access at any time, not only when an agent asks.";
    public const string Lasts = "The access lasts until you withdraw it.";
    public const string ForAllOf = "The access is for more than this connection's address. The address is below.";
    public const string ForAllOfLabel = "For all of";
    public const string NoScopes = "The service doesn't say what the access allows.";
    public const string IsNew = "new";
    public const string MoreBelow = "There is more than fits here. Scroll down to read all of it.";
    public const string OwnIdUsed = "The client id you entered is used.";
    public const string OwnIdForAnother = "The client id you entered is for another service, or for another address of this connection, so it isn't used.";

    // DQ-381: a client id of the user's.
    public const string ClientIdLabel = "Client id";
    public const string ClientIdMissing = "Enter a client id first.";
    public const string UseClientId = "Use this client id";
    public const string Back = "Back";
    public const string ReturnAddressText = "Give it exactly this return address:";
    public const string EnterIt = "Enter the client id it gives you.";
    public const string ReturnAddressPort = "Saffron adds a port to it, another one each time, so the service has to allow any port.";
    public const string ClientIdKept = "Saved in Saffron's settings, not in the connections file, and used only for this address and this service.";
    public const string ClientIdEmpty = "Leave it empty to use none.";
    public const string Copy = "Copy";
    public const string CopyName = "Copy the return address";
    public const string Copied = "The return address was copied.";

    // DQ-382: why the last one ended, where the engine's sentence isn't all.
    public const string LookAtConnection = "Look at the connection before you sign in again.";
    public const string LookAtFile = "Look at the file.";
    public const string KeptBefore = "An access that was kept already stays.";
    public const string NotKeptButSignedIn = "The keychain didn't take the new access. You are signed in with the one from before.";
    public const string NotSavedButSignedIn = "Saffron couldn't write its own database, so the new access may not have been kept. What this page says is what counts now.";

    // DQ-388. It can be an access in the keychain, or only a client id in Saffron's own settings: the engine doesn't say which.
    public const string LeftKept = "Something of it is still kept.";

    /// <summary>The codes of a sign-in's end that need more than their sentence (Saffron.Core's <c>SignInCodes</c>, which this assembly can't see; a test holds them alike).</summary>
    internal const string WantsClientIdCode = "sign_in_wants_client_id";
    internal const string ChangedCode = "sign_in_changed";
    internal const string FileNotReadCode = "sign_in_file_not_read";
    internal const string NotSavedCode = "sign_in_not_saved";
    internal const string NotKeptCode = "sign_in_not_kept";

    /// <summary>The codes of a connection that failed for want of a sign-in, which its own part of the page says better (<c>ConnectionCodes</c>).</summary>
    public static readonly IReadOnlyList<string> AsksForSignInCodes = ["wants_sign_in", "must_sign_in"];

    /// <summary>The state's words while a sign-in is what counts for the connection; null when another state is.</summary>
    public static string? StateOf(ConnectionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.SignIn switch
        {
            { Attempt: { } attempt } => StateOf(attempt.Step),
            { State: ConnectionSignInState.Needed, WhyNot: null } when IsStopped(row) => Needed,
            { State: ConnectionSignInState.Again, WhyNot: null } when IsStopped(row) => Again,
            _ => null,
        };
    }

    public static string StateOf(ConnectionSignInStep step) => step switch
    {
        ConnectionSignInStep.Reading => Reading,
        ConnectionSignInStep.Asking => Asking,
        ConnectionSignInStep.Opening => Opening,
        ConnectionSignInStep.Waiting => Waiting,
        ConnectionSignInStep.Finishing => Finishing,
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Not a step a sign-in has."),
    };

    /// <summary>The colour's half of <see cref="StateOf(ConnectionRow)"/>.</summary>
    internal static StatusMarkKind? MarkOf(ConnectionRow row) =>
        StateOf(row) is null ? null : row.SignIn!.Attempt is { Step: not ConnectionSignInStep.Asking } ? StatusMarkKind.Working : StatusMarkKind.NeedsYou;

    private static bool IsStopped(ConnectionRow row) => row.State is ConnectionRunState.NotRunning or ConnectionRunState.Failed;

    /// <summary>How it stands, first in its part of the page.</summary>
    /// <param name="zone">The user's.</param>
    /// <param name="isOffered">There is a button to sign in with.</param>
    public static string StandingOf(ConnectionSignInRow row, TimeZoneInfo zone, bool isOffered)
    {
        ArgumentNullException.ThrowIfNull(row);
        string since = row.Since is DateTimeOffset then ? string.Create(CultureInfo.CurrentCulture, $" since {TimeZoneInfo.ConvertTime(then, zone):d MMMM yyyy, HH:mm}") : string.Empty;
        string at = row.Service is { } service ? $" to {service.Host}" : string.Empty;
        return row.State switch
        {
            ConnectionSignInState.SignedIn => $"You are signed in{at}{since}.",
            ConnectionSignInState.Again => $"You were signed in{at}{since}. {AgainText}{(isOffered ? " " + AgainToGoOn : string.Empty)}",
            ConnectionSignInState.Needed => NeededText,
            ConnectionSignInState.NotAskedFor => NotAskedForText,
            _ => throw new ArgumentOutOfRangeException(nameof(row), row.State, "Not a state a sign-in has."),
        };
    }

    /// <summary>What goes on now, for a sign-in that is under way.</summary>
    public static string TextOf(ConnectionSignInStep step) => step switch
    {
        ConnectionSignInStep.Reading => ReadingText,
        ConnectionSignInStep.Asking => AskingText,
        ConnectionSignInStep.Opening => OpeningText,
        ConnectionSignInStep.Waiting => WaitingText,
        ConnectionSignInStep.Finishing => FinishingText,
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Not a step a sign-in has."),
    };

    /// <summary>An access that isn't here any more, or never was, and that its service can count still. It can be there beside another the user is signed in with.</summary>
    /// <param name="isLeft">Something of the connection's is still in the keychain, so nothing is said to be deleted.</param>
    public static string MayCountAt(ConnectionSite service, bool isLeft)
    {
        ArgumentNullException.ThrowIfNull(service);
        return isLeft
            ? $"{service.Host} may still count this access; you can withdraw it there."
            : $"Saffron has deleted an access here, or didn't keep one. {service.Host} may still count it; you can withdraw it there.";
    }

    public static string? ReadsAs(ConnectionSite? site) => site?.ReadableHost is string readable ? ConnectionSentences.HostReadsAs(site.Host, readable) : null;

    /// <summary>Why the last sign-in ended, and what to do; null when there is nothing to say.</summary>
    public static string? EndedOf(ConnectionSignInRow row, bool isUsers)
    {
        ArgumentNullException.ThrowIfNull(row);
        bool isSignedIn = row.State == ConnectionSignInState.SignedIn;
        return row switch
        {
            { Problem: null } => null,
            { ProblemCode: NotKeptCode } when isSignedIn => NotKeptButSignedIn,
            { ProblemCode: NotSavedCode } when isSignedIn => NotSavedButSignedIn,
            { ProblemCode: ChangedCode } => $"{row.Problem} {LookAtConnection}",
            { ProblemCode: FileNotReadCode } => $"{row.Problem} {LookAtFile}{(isUsers ? " " + KeptBefore : string.Empty)}",
            { ProblemCode: WantsClientIdCode } => $"{row.Problem} Press {(row.State == ConnectionSignInState.Needed ? SignIn : Again)}: once Saffron has read what the service says, you can enter one.",
            _ => row.Problem,
        };
    }

    public static string ToolsAndAgents(int tools, int agents) =>
        string.Create(CultureInfo.CurrentCulture, $"{(tools == 1 ? "1 tool of this connection is" : $"{tools:N0} tools of this connection are")} on Allow, and {(agents == 1 ? "1 agent has it" : $"{agents:N0} agents have it")}.");

    /// <summary>
    /// The most of a project's name in the warning, its ellipsis included: a folder's name can come from a repository's author, and must leave the rest in view.
    /// </summary>
    internal const int LongestName = ConnectionWords.LongestProjectName;

    /// <param name="project">As drawn; null when nobody knows its name. The warning does without one that no count can bound.</param>
    public static string FromProject(string? project) =>
        project is null || !project.All(IsOfOrdinaryWidth) ? $"This connection comes from a project. {ChosenByProject}" : $"This connection comes from the project {ConnectionWords.CutProject(project)}. {ChosenByProject}";

    /// <summary>The warning has the whole name, so the details needn't.</summary>
    internal static bool IsNamedWhole(string? project) => project is null || (project.Length <= LongestName && project.All(IsOfOrdinaryWidth));

    /// <summary>Latin, Greek, Cyrillic, and the scripts whose characters are one square each. Elsewhere one can be as wide as many, and marks can stand on each other.</summary>
    private static bool IsOfOrdinaryWidth(char character) =>
        character is (>= ' ' and <= '\u052f') or (>= '\u3040' and <= '\u30ff') or (>= '\u3400' and <= '\u9fff') or (>= '\uac00' and <= '\ud7a3') or '\ufffd'
        && CharUnicodeInfo.GetUnicodeCategory(character) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Control);

    public static string AnotherService(ConnectionSite last, ConnectionSite now)
    {
        ArgumentNullException.ThrowIfNull(last);
        ArgumentNullException.ThrowIfNull(now);
        return $"Last time you signed in at {last.Host}. This time it is {now.Host}.";
    }

    /// <summary>Over the list, which can be longer than what is in view: how long it is comes first.</summary>
    public static string ScopesTitle(int count) => string.Create(CultureInfo.CurrentCulture, $"It asks for {count:N0} {(count == 1 ? "thing" : "things")}, in the service's own words:");

    public static string ClientIdTitle(ConnectionSite service) => $"Your client id at {(service ?? throw new ArgumentNullException(nameof(service))).Host}";

    /// <summary>The first of the steps. The return address and the client id are the others.</summary>
    public static string Register(ConnectionSite service) =>
        $"Register an app with {(service ?? throw new ArgumentNullException(nameof(service))).Host}. Choose a kind that has no client secret, often called native or desktop: Saffron can't take one.";

    public static string WantsClientId(ConnectionSite service) => $"{(service ?? throw new ArgumentNullException(nameof(service))).Host} doesn't take Saffron by itself. It wants a client id that you got there.";
}
