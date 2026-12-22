namespace Saffron.Hosts.GitHub.Tests.Support;

/// <summary>Fixtures shaped as GitHub answers, with extra fields as the real API sends.</summary>
public static class Json
{
    public const string Repository = """{"id":1,"name":"hello.world","full_name":"octo-org/hello.world","private":true,"default_branch":"main","owner":{"login":"octo-org"}}""";

    public static string PullRequest(int number = 12, bool draft = false, string? sha = null, string state = "open", bool merged = false) =>
        "{\"id\":99,\"number\":" + number + ",\"state\":\"" + state + "\",\"draft\":" + (draft ? "true" : "false") + ",\"merged\":" + (merged ? "true" : "false")
        + ",\"title\":\"t\",\"html_url\":\"https://evil.example/x\",\"head\":{\"ref\":\"feature\",\"sha\":\"" + (sha ?? new string('b', 40))
        + "\",\"label\":\"octo-org:feature\"},\"base\":{\"ref\":\"main\"}}";

    /// <summary>An item of a list of pull requests: GitHub's shorter shape, which has no <c>merged</c>.</summary>
    public static string ListedPullRequest(int number = 12, bool draft = false, string? sha = null) =>
        "{\"id\":99,\"number\":" + number + ",\"state\":\"open\",\"draft\":" + (draft ? "true" : "false")
        + ",\"title\":\"t\",\"html_url\":\"https://evil.example/x\",\"head\":{\"ref\":\"feature\",\"sha\":\"" + (sha ?? new string('b', 40))
        + "\",\"label\":\"octo-org:feature\"},\"base\":{\"ref\":\"main\"}}";

    public static string PullRequestList(params string[] items) => "[" + string.Join(",", items) + "]";

    public static string CheckRuns(int total, params (string Name, string Status, string? Conclusion)[] runs) =>
        $$"""{"total_count":{{total}},"check_runs":[{{string.Join(",", runs.Select(run => $$"""{"id":1,"name":"{{run.Name}}","status":"{{run.Status}}","conclusion":{{(run.Conclusion is null ? "null" : "\"" + run.Conclusion + "\"")}}}"""))}}]}""";

    public static string Status(params (string Context, string State)[] statuses) =>
        $$"""{"state":"pending","sha":"{{new string('a', 40)}}","total_count":{{statuses.Length}},"statuses":[{{string.Join(",", statuses.Select(status => $$"""{"context":"{{status.Context}}","state":"{{status.State}}"}"""))}}]}""";

    public static string Error(string message, params string[] errorMessages) =>
        $$"""{"message":"{{message}}","errors":[{{string.Join(",", errorMessages.Select(error => $$"""{"resource":"PullRequest","code":"custom","message":"{{error}}"}"""))}}],"documentation_url":"https://docs.github.com"}""";
}
