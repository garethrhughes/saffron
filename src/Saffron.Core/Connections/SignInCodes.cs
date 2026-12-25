namespace Saffron.Core.Connections;

/// <summary>
/// Why a sign-in ended without one, or an access can't be used (feature 0043). Fixed words: safe in a log, and never a service's. The words for the user are
/// provisional and hold nothing of the connection or the service.
/// </summary>
public static class SignInCodes
{
    /// <summary>The server didn't ask for a sign-in when Saffron asked it.</summary>
    public const string NotAskedFor = "sign_in_not_asked_for";

    /// <summary>The connection's address is http.</summary>
    public const string NotEncrypted = "sign_in_not_encrypted";

    /// <summary>The connection has an <c>Authorization</c> header of its own, where the access would go.</summary>
    public const string HasKey = "sign_in_has_key";

    /// <summary>The server's details of its sign-in aren't where the protocol has them.</summary>
    public const string NoDetails = "sign_in_no_details";

    /// <summary>They can't be used: for another address, elsewhere than they may be, too long, or no such document (AC-5, AC-7).</summary>
    public const string DetailsRefused = "sign_in_details_refused";

    /// <summary>The service's details aren't where the protocol has them.</summary>
    public const string NoService = "sign_in_no_service";

    /// <summary>They can't be used: another service's, an address that may not be, or no such document (AC-6, AC-7).</summary>
    public const string ServiceRefused = "sign_in_service_refused";

    /// <summary>The service doesn't say that it checks who comes back with the code, in the one way Saffron uses (PKCE with S256).</summary>
    public const string NoProof = "sign_in_no_s256";

    /// <summary>An address of the sign-in leads where it may not (AC-4).</summary>
    public const string PlaceRefused = "sign_in_place_refused";

    public const string NotReached = "sign_in_not_reached";
    public const string NotTrusted = "sign_in_not_trusted";

    /// <summary>The service didn't register Saffron, or for another return address.</summary>
    public const string NotRegistered = "sign_in_not_registered";

    /// <summary>The service takes no registration, and the user has given no client id for it (AC-8).</summary>
    public const string WantsClientId = "sign_in_wants_client_id";

    /// <summary>The address to open is longer than Saffron opens (AC-10).</summary>
    public const string PageTooLong = "sign_in_page_too_long";

    public const string NoPort = "sign_in_no_port";
    public const string NoBrowser = "sign_in_no_browser";

    /// <summary>The user, or the service, said no.</summary>
    public const string Denied = "sign_in_denied";

    /// <summary>The service sent the browser back with an error.</summary>
    public const string ServiceError = "sign_in_service_error";

    /// <summary>The answer isn't from the service that was asked (AC-14).</summary>
    public const string WrongService = "sign_in_wrong_service";

    /// <summary>The service didn't take the code, or the refresh token.</summary>
    public const string NotGiven = "sign_in_not_given";

    /// <summary>It gave something Saffron can't use: of another kind than <c>Bearer</c>, or one that fits in no header (AC-17).</summary>
    public const string NotUsable = "sign_in_not_usable";

    public const string TimedOut = "sign_in_timed_out";
    public const string Cancelled = "sign_in_cancelled";

    /// <summary>The connection was changed or removed, or its project's file, while the user signed in (AC-11).</summary>
    public const string Changed = "sign_in_changed";

    /// <summary>The connections file couldn't be used just then, so nobody can say whether the connection is as it was. What was kept already stays (AC-11).</summary>
    public const string FileNotRead = "sign_in_file_not_read";

    public const string NotSaved = "sign_in_not_saved";

    /// <summary>The system's keychain didn't take the access.</summary>
    public const string NotKept = "sign_in_not_kept";

    /// <summary>What to tell the user of <paramref name="code"/>.</summary>
    public static string Sentence(string code) => code switch
    {
        NotAskedFor => "The site didn't ask for a sign-in.",
        NotEncrypted => "Signing in works only with an address that begins with https://. Over http:// anyone on the way could read the access.",
        HasKey => "This connection sends an Authorization header of its own. Take that out to sign in with a browser.",
        NoDetails => "The site wants a sign-in, but doesn't say where.",
        DetailsRefused => "What the site says about its sign-in can't be used.",
        NoService => "The service the site names for signing in doesn't say how it works.",
        ServiceRefused => "What the sign-in service says about itself can't be used.",
        NoProof => "The sign-in service doesn't offer the protection Saffron needs (PKCE with S256).",
        PlaceRefused => "The sign-in leads to this computer or into a private network, where it can't go.",
        NotReached => "The site or its sign-in service can't be reached.",
        NotTrusted => "No secure connection could be made for the sign-in, or this computer doesn't trust the certificate.",
        NotRegistered => "The sign-in service didn't take Saffron as an app.",
        WantsClientId => "The sign-in service wants a client id.",
        PageTooLong => "The address of the sign-in page is too long.",
        NoPort => "Saffron couldn't wait for the browser's answer on this computer.",
        NoBrowser => "The browser couldn't be opened.",
        Denied => "The access was refused.",
        ServiceError => "The sign-in service answered with an error.",
        WrongService => "The answer didn't come from the service Saffron asked. Nothing of it was used.",
        NotGiven => "The sign-in service didn't give the access.",
        NotUsable => "The sign-in service gave an access Saffron can't use.",
        TimedOut => "The sign-in took longer than five minutes.",
        Cancelled => "The sign-in was cancelled.",
        Changed => "The connection changed while you signed in, so nothing was kept.",
        FileNotRead => "The connections file can't be read or used now, so the sign-in ended.",
        NotSaved => "Saffron couldn't write its own database, so you aren't signed in.",
        NotKept => "The keychain didn't take the access, so you aren't signed in.",
        _ => "It didn't work.",
    };

    public static bool IsKnown(string code) => !string.Equals(Sentence(code), Sentence(string.Empty), StringComparison.Ordinal);
}

/// <summary>A sign-in, a renewal or a withdrawal didn't go on. It holds a code and nothing else: no address, no answer and no cause.</summary>
public sealed class SignInException(string code, bool isLasting = true) : Exception("A sign-in didn't go on: " + code)
{
    /// <summary>One of <see cref="SignInCodes"/>.</summary>
    public string Code { get; } = code;

    /// <summary>False for a fault of the network or the service's own (a 5xx), after which the same may work.</summary>
    public bool IsLasting { get; } = isLasting;
}
