using Saffron.Contracts.Connections;
using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

/// <summary>
/// What the user reads before their browser opens (feature 0043, AC-10, AC-27; R-097). Who gets the access stands first, then whether a project chose it, and neither scrolls away; then all that is to be
/// known of it, each on a line of its own; last what is asked for, as only that has a length a service chooses. The address that opens is not in it.
/// </summary>
internal static class SignInDialog
{
    public const int CancelButton = 0;
    public const int ClientIdButton = 1;
    public const int OpenButton = 2;

    /// <summary>The most characters of a connection that surely fit in the title's one line.</summary>
    private const int LongestTitle = 30;

    /// <param name="called">What the connection is called on the page.</param>
    /// <param name="isUsers">It is the user's own and no project's. A project's can come without the project's name.</param>
    public static DialogRequest For(ConnectionSignInQuestion question, string called, bool isUsers)
    {
        List<DialogRun> who = [.. Who(question)];
        List<IReadOnlyList<DialogRun>> warnings = question.HostsDiffer ? [who] : [];
        if (!isUsers)
        {
            warnings.Add([new DialogRun(SignInSentences.FromProject(question.ProjectName))]);
        }

        List<DialogDetail> details = [.. Details(question, called, isUsers)];
        IReadOnlyList<DialogRun>[] stays = question.HostsDiffer ? [.. warnings] : [who, .. warnings];

        // Also for one that is further down than the window shows: the button beside it must not look like the way on (review 0003, answer 2).
        bool warns = warnings.Count > 0 || details.Exists(detail => detail.Kind == DialogDetailKind.Warning);
        IEnumerable<string> fixedWords = stays.Select(runs => string.Concat(runs.Select(run => run.Text)));
        return new DialogRequest(
            $"Sign in to {called}",
            question.HostsDiffer ? [] : who,
            warnings,
            [
                new DialogButton(SignInSentences.Cancel, DialogButtonKind.Ghost, string.Join(' ', [.. fixedWords, .. details.Select(detail => detail.Said)])),
                new DialogButton(question.ClientId == ConnectionClientIdUse.Used ? SignInSentences.OtherClientId : SignInSentences.OwnClientId, DialogButtonKind.Ghost),
                new DialogButton(SignInSentences.OpenBrowser, warns ? DialogButtonKind.Raised : DialogButtonKind.Filled),
            ],
            FocusedButton: CancelButton,
            CancelButton,
            DialogWidth.Wide,
            Details: details.Count == 0 ? null : new DialogDetails(details, SignInSentences.MoreBelow));
    }

    /// <summary>The account at stake can be the one at the page that opens: the server's own service can name any page (R-097). So its host stands here and doesn't scroll.</summary>
    private static IEnumerable<DialogRun> Who(ConnectionSignInQuestion question)
    {
        yield return new DialogRun(question.Server.Host, DialogRunStyle.Strong);
        yield return new DialogRun(" will be able to act as you at ");
        yield return new DialogRun(question.Service.Host, DialogRunStyle.Strong);
        if (question.Page is { } page)
        {
            yield return new DialogRun(", or at ");
            yield return new DialogRun(page.Host, DialogRunStyle.Strong);
            yield return new DialogRun(", whose page opens");
        }

        string asks = question.Scopes.Count == 0 ? SignInSentences.NoScopes : SignInSentences.AsksForListed;
        yield return new DialogRun($". {asks} {(question.Page is null ? SignInSentences.CannotCheck : SignInSentences.CannotCheckAll)}");
    }

    /// <summary>Saffron's own short sentences first, then what others choose the length of: that can't push the first out of view.</summary>
    private static IEnumerable<DialogDetail> Details(ConnectionSignInQuestion question, string called, bool isUsers)
    {
        // Infosec W-1: the warnings too come before any address or long name. What this one is about is further down.
        if (question.ForAllOf is not null)
        {
            yield return DialogDetail.Warning(SignInSentences.ForAllOf);
        }

        if (isUsers)
        {
            yield return DialogDetail.Text(SignInSentences.ToolsAndAgents(question.ToolsOnAllow, question.Agents));
        }

        if (question.Lasts)
        {
            yield return DialogDetail.Text(SignInSentences.Lasts);
        }

        if (question.ClientId != ConnectionClientIdUse.None)
        {
            yield return DialogDetail.Text(question.ClientId == ConnectionClientIdUse.Used ? SignInSentences.OwnIdUsed : SignInSentences.OwnIdForAnother);
        }

        bool isAtTheSameHost = question.LastService is { } before && before.Host == question.Service.Host;
        if (isAtTheSameHost)
        {
            yield return DialogDetail.Warning(SignInSentences.AnotherAtTheSameHost);
        }
        else if (question.LastService is { } last)
        {
            yield return DialogDetail.Warning(SignInSentences.AnotherService(last, question.Service));
        }

        // The title has one line, and the warning the beginning of the project's name.
        if (called.Length > LongestTitle || !SignInSentences.IsNamedWhole(question.ProjectName))
        {
            yield return DialogDetail.Fact(SignInSentences.ConnectionLabel, called);
        }

        if (!isAtTheSameHost && question.LastService is { } lastSite)
        {
            foreach (DialogDetail line in ReadsAs(SignInSentences.LastServiceLabel, lastSite))
            {
                yield return line;
            }
        }

        foreach (DialogDetail line in (DialogDetail[])
        [
            DialogDetail.Fact(SignInSentences.SiteLabel, question.Server.Host), .. ReadsAs(SignInSentences.SiteLabel, question.Server),
            DialogDetail.Fact(SignInSentences.ServiceLabel, question.Service.Host), .. ReadsAs(SignInSentences.ServiceLabel, question.Service),
        ])
        {
            yield return line;
        }

        if (question.Page is { } page)
        {
            yield return DialogDetail.Fact(SignInSentences.PageLabel, page.Host);
            foreach (DialogDetail line in ReadsAs(SignInSentences.PageLabel, page))
            {
                yield return line;
            }
        }

        if (isAtTheSameHost && question.LastServiceAddress is string address)
        {
            yield return DialogDetail.Fact(SignInSentences.LastTimeLabel, address);
            yield return DialogDetail.Fact(SignInSentences.ThisTimeLabel, question.ServiceAddress);
        }
        else if (new Uri(question.ServiceAddress).AbsolutePath != "/")
        {
            yield return DialogDetail.Fact(SignInSentences.ServiceAddressLabel, question.ServiceAddress);
        }

        if (question.ForAllOf is string all)
        {
            yield return DialogDetail.Fact(SignInSentences.ForAllOfLabel, all);
        }

        if (question.Scopes.Count == 0)
        {
            yield break;
        }

        yield return DialogDetail.Heading(SignInSentences.ScopesTitle(question.Scopes.Count));
        foreach (ConnectionSignInScope scope in question.Scopes)
        {
            yield return DialogDetail.Literal(scope.Shown, scope.IsNew ? SignInSentences.IsNew : null);
        }
    }

    private static IEnumerable<DialogDetail> ReadsAs(string label, ConnectionSite site) =>
        site.ReadableHost is string readable ? [DialogDetail.Fact($"{label} {SignInSentences.ReadsAsLabel}", readable)] : [];

    /// <summary>All that is drawn of it is the same. Its scopes are a new list each time the engine tells of it.</summary>
    public static bool IsSame(ConnectionSignInQuestion? one, ConnectionSignInQuestion? other) =>
        ReferenceEquals(one, other) || (one is not null && other is not null && one with { Scopes = other.Scopes } == other && one.Scopes.SequenceEqual(other.Scopes));
}
