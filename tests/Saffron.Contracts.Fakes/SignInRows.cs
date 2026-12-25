using Saffron.Contracts.Connections;

namespace Saffron.Contracts.Fakes;

/// <summary>A row for each way a sign-in can stand (feature 0043), for the page that draws them. Every host is made up.</summary>
public static class SignInRows
{
    public static readonly ConnectionSite Server = new("docs.example.com");
    public static readonly ConnectionSite Service = new("accounts.example.com");
    private static readonly DateTimeOffset Then = new(2026, 12, 20, 9, 30, 0, TimeSpan.Zero);

    /// <summary>The dialog of the usual case.</summary>
    public static readonly ConnectionSignInQuestion Question = new("q1", Server, Service, [new ConnectionSignInScope("docs.read", IsNew: true), new ConnectionSignInScope("docs.write", IsNew: true)])
    {
        ServiceAddress = "https://accounts.example.com/",
        HostsDiffer = true,
        ToolsOnAllow = 1,
        Agents = 1,
    };

    /// <summary>All that a dialog can have to say at once, for a project's connection.</summary>
    public static readonly ConnectionSignInQuestion LongQuestion = new("q2", new ConnectionSite("xn--orchrd-3ve.example.com:8443") { ReadableHost = "orch\u0430rd.example.com:8443" }, Service with { ReadableHost = "\u0430ccounts.example.com" },
        [new ConnectionSignInScope("docs.read", IsNew: false), new ConnectionSignInScope("everything\ufffd", IsNew: true)])
    {
        ServiceAddress = "https://accounts.example.com/orchard",
        Page = new ConnectionSite("login.example.net") { ReadableHost = "l\u043egin.example.net" },
        HostsDiffer = true,
        Lasts = true,
        ForAllOf = "https://xn--orchrd-3ve.example.com:8443/",
        LastService = new ConnectionSite("old.example.com") { ReadableHost = "\u043eld.example.com" },
        LastServiceAddress = "https://old.example.com/",
        ProjectName = "orchard",
        ToolsOnAllow = 3,
        Agents = 2,
        ClientId = ConnectionClientIdUse.ForAnother,
    };

    /// <summary>The last sign-in was at another service of the same host.</summary>
    public static readonly ConnectionSignInQuestion SameHostQuestion = Question with
    {
        Id = "q4",
        ServiceAddress = "https://accounts.example.com/orchard",
        LastService = Service,
        LastServiceAddress = "https://accounts.example.com/birch",
    };

    /// <summary>The service takes no app by itself, so the user has to give an id first.</summary>
    public static readonly ConnectionSignInQuestion ClientIdQuestion = Question with { Id = "q3", Scopes = [], WantsClientId = true };

    private static readonly ConnectionSignInRow Needed = new(ConnectionSignInState.Needed) { CanStart = true };
    private static readonly ConnectionSignInRow SignedIn = new(ConnectionSignInState.SignedIn) { Service = Service, Since = Then };

    /// <summary>Each by a name of its own.</summary>
    public static IReadOnlyDictionary<string, ConnectionSignInRow> All { get; } = new Dictionary<string, ConnectionSignInRow>
    {
        ["not asked for"] = new(ConnectionSignInState.NotAskedFor),
        ["needed"] = Needed,
        ["cannot"] = new(ConnectionSignInState.Needed) { WhyNot = "A made-up reason why there can be none." },
        ["ended"] = Needed with { Problem = "A made-up reason why it ended.", ProblemCode = "made_up" },
        ["address changed"] = Needed with { WasDeletedForAddress = true, MayCountAt = Service },
        ["signed out"] = Needed with { MayCountAt = Service },
        ["signed in"] = SignedIn,
        ["until closed"] = SignedIn with { IsOnlyUntilClosed = true },
        ["wants more"] = SignedIn with { CanStart = true, WantsMore = true },
        ["again"] = new(ConnectionSignInState.Again) { CanStart = true, Service = Service, Since = Then },
        ["reading"] = Needed with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Reading, null) },
        ["asking"] = Asking(Question),
        ["asking all"] = Asking(LongQuestion),
        ["asking, another at the same host"] = Asking(SameHostQuestion),
        ["asking for an id"] = Asking(ClientIdQuestion),
        ["opening"] = Needed with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Opening, Question) },
        ["waiting"] = Needed with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Waiting, Question) },
        ["finishing"] = Needed with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Finishing, Question) },
        ["again, waiting"] = new(ConnectionSignInState.Again) { CanStart = true, Service = Service, Since = Then, Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Waiting, Question) },
    };

    /// <summary>What is left of connections that are gone.</summary>
    public static IReadOnlyList<ConnectionSignInLeft> Left { get; } =
    [
        new(ConnectionRef.User("mail"), IsKept: true) { MayCountAt = Service },
        new(new ConnectionRef("p1", "orchard-docs"), IsKept: false) { ProjectName = "orchard", MayCountAt = new ConnectionSite("login.example.net") },
    ];

    private static ConnectionSignInRow Asking(ConnectionSignInQuestion question) => Needed with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, question) };
}
