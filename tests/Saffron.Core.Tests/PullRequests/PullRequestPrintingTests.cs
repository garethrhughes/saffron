using Saffron.Core.Git;
using Saffron.Core.PullRequests;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.PullRequests;

/// <summary>
/// Feature 0036, AC-15: a pull request's values print no repository, branch, title, body or check name, so a stray interpolation or a
/// failed assertion's message cannot put one in a log.
/// </summary>
public sealed class PullRequestPrintingTests
{
    [Fact]
    public void A_repository_prints_its_host_only()
    {
        string printed = new PullRequestRepository("github.com", "secret-owner", "secret-repo").ToString();

        printed.ShouldContain("github.com");
        printed.ShouldNotContain("secret-owner");
        printed.ShouldNotContain("secret-repo");
    }

    [Fact]
    public void A_draft_prints_no_branch_title_or_body()
    {
        string printed = new PullRequestDraft("secret-branch", "secret title", "secret body", Draft: true).ToString();

        printed.ShouldNotContain("secret");
        printed.ShouldContain("True");
    }

    [Fact]
    public void A_check_prints_its_state_but_not_its_name()
    {
        string printed = new CheckResult("secret-check", CheckState.Failed).ToString();

        printed.ShouldNotContain("secret-check");
        printed.ShouldContain("Failed");
    }

    [Fact]
    public void A_hosted_repository_prints_no_branch()
    {
        new HostedRepository("secret-default").ToString().ShouldNotContain("secret-default");
    }

    [Fact]
    public void A_recognised_repository_prints_no_name()
    {
        new RepositoryRecognised(new PullRequestRepository("github.com", "secret-owner", "secret-repo")).ToString().ShouldNotContain("secret");
    }

    [Fact]
    public void A_report_prints_no_check_name()
    {
        new ChecksReport([new CheckResult("secret-check", CheckState.Passed)], MoreThanRead: false).ToString().ShouldNotContain("secret-check");
    }

    [Fact]
    public void A_push_address_prints_no_path()
    {
        new PushAddress("https", "github.com", null, "secret-owner/secret-repo.git").ToString().ShouldNotContain("secret");
    }
}
