using Saffron.Contracts.Connections;
using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

/// <summary>
/// What the user reads before their browser opens (feature 0043, AC-10, AC-27; R-097). Who gets the access stands first and never scrolls away; then all that is to be
/// known of it, each on a line of its own; last what is asked for, as only that has a length a service chooses. The address that opens is not in it.
/// </summary>
internal static class SignInDialog
{
    public const int CancelButton = 0;
    public const int ClientIdButton = 1;
    public const int OpenButton = 2;

    /// <param name="called">What the connection is called on the page.</param>
    /// <param name="isUsers">It is the user's own and no project's. A project's can come without the project's name.</param>
    public static DialogRequest For(ConnectionSignInQuestion question, string called, bool isUsers)
    {
        List<DialogRun> who =
        [
            new(question.Server.Host, DialogRunStyle.Strong),
            new(" will be able to act as you at "),
            new(question.Service.Host, DialogRunStyle.Strong),
            new($", with what is listed here. {SignInSentences.CannotCheck}"),
        ];
        List<DialogDetail> details = [.. Details(question, isUsers)];
        return new DialogRequest(
            $"Sign in to {called}",
            question.HostsDiffer ? [] : who,
            question.HostsDiffer ? [who] : [],
            [
                new DialogButton(SignInSentences.Cancel, DialogButtonKind.Ghost, string.Join(' ', [string.Concat(who.Select(run => run.Text)), .. details.Select(detail => detail.Said)])),
                new DialogButton(question.ClientId == ConnectionClientIdUse.Used ? SignInSentences.OtherClientId : SignInSentences.OwnClientId, DialogButtonKind.Raised),
                new DialogButton(SignInSentences.OpenBrowser, DialogButtonKind.Filled),
            ],
            FocusedButton: CancelButton,
            CancelButton,
            DialogWidth.Link,
            Details: new DialogDetails(details, SignInSentences.MoreBelow));
    }

    private static IEnumerable<DialogDetail> Details(ConnectionSignInQuestion question, bool isUsers)
    {
        foreach (DialogDetail line in (DialogDetail[])[.. ReadsAs(SignInSentences.SiteLabel, question.Server), .. ReadsAs(SignInSentences.ServiceLabel, question.Service)])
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

        yield return isUsers ? DialogDetail.Text(SignInSentences.ToolsAndAgents(question.ToolsOnAllow, question.Agents)) : DialogDetail.Warning(SignInSentences.FromProject(question.ProjectName));
        if (question.LastService is { } last)
        {
            yield return DialogDetail.Warning(SignInSentences.AnotherService(last, question.Service));
            foreach (DialogDetail line in ReadsAs(SignInSentences.LastServiceLabel, last))
            {
                yield return line;
            }
        }

        if (question.ForAllOf is string all)
        {
            yield return DialogDetail.Warning(SignInSentences.ForAllOf);
            yield return DialogDetail.Literal(all);
        }

        if (question.Lasts)
        {
            yield return DialogDetail.Text(SignInSentences.Lasts);
        }

        if (question.ClientId != ConnectionClientIdUse.None)
        {
            yield return DialogDetail.Text(question.ClientId == ConnectionClientIdUse.Used ? SignInSentences.OwnIdUsed : SignInSentences.OwnIdForAnother);
        }

        if (question.Scopes.Count == 0)
        {
            yield return DialogDetail.Text(SignInSentences.NoScopes);
            yield break;
        }

        yield return DialogDetail.Text(SignInSentences.ScopesTitle(question.Scopes.Count));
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
