using Saffron.Contracts.Commits;
using Saffron.Core.Git;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.PullRequests;

/// <summary>Feature 0036, AC-15: a refused opening is logged by a fixed code, one per reason, each in snake case.</summary>
public sealed class RefusalCodeTests
{
    [Fact]
    public void Every_refusal_has_its_own_snake_case_code()
    {
        string[] codes = [.. Enum.GetValues<PullRequestRefusal>().Select(ThreadEngine.CodeOf)];

        codes.Distinct(StringComparer.Ordinal).Count().ShouldBe(codes.Length);
        codes.ShouldAllBe(code => code != "unknown" && code.All(character => character == '_' || char.IsAsciiLetterLower(character)));
    }

    [Theory]
    [InlineData(PullRequestRefusal.TokenRefused, "token_refused")]
    [InlineData(PullRequestRefusal.NoCommitsBetween, "no_commits_between")]
    [InlineData(PullRequestRefusal.ThreadWorking, "thread_working")]
    [InlineData(PullRequestRefusal.HiddenCharacters, "hidden_characters")]
    public void A_refusal_is_logged_by_its_host_code(PullRequestRefusal refusal, string code)
    {
        ThreadEngine.CodeOf(refusal).ShouldBe(code);
    }

    // ADR 0075: git's own refusals of a push, each said as what it is and none as "failed".
    [Theory]
    [InlineData(PushCodes.DestinationChanged, PushRefusal.DestinationChanged)]
    [InlineData(PushCodes.ConfigurationInTree, PushRefusal.ConfigurationInTree)]
    [InlineData(PushCodes.ProgramInTree, PushRefusal.ProgramInTree)]
    [InlineData(PushCodes.ProgramLeftOut, PushRefusal.ProgramLeftOut)]
    [InlineData(PushCodes.LfsAddressChanged, PushRefusal.LfsAddressChanged)]
    [InlineData(PushCodes.HooksChanged, PushRefusal.HooksChanged)]
    [InlineData(PushCodes.HooksNotChanged, PushRefusal.HooksNotChanged)]
    public void A_push_git_was_not_run_for_keeps_its_reason(string code, PushRefusal reason)
    {
        ThreadEngine.PushRefusalOf(code).ShouldBe(reason);
    }
}
