using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0035, AC-6: reading <c>git push --porcelain</c>'s line for the pushed ref, the fixed code a failure gets from git's
/// words in the C locale, and the reason handed back with no URL's user name or password in it, bounded.
/// </summary>
public sealed class PushOutputTests
{
    private const string Ref = "refs/heads/saffron/tidy-0193a6:refs/heads/saffron/tidy-0193a6";

    private static string Porcelain(string line) => "To /tmp/remote.git\n" + line + "\nDone\n";

    [Theory]
    [InlineData("*\t" + Ref + "\t[new branch]", '*', "[new branch]", null)]
    [InlineData(" \t" + Ref + "\t0123abc..4567def", ' ', "0123abc..4567def", null)]
    [InlineData("=\t" + Ref + "\t[up to date]", '=', "[up to date]", null)]
    [InlineData("!\t" + Ref + "\t[rejected] (non-fast-forward)", '!', "[rejected]", "non-fast-forward")]
    [InlineData("!\t" + Ref + "\t[remote rejected] (pre-receive hook declined)", '!', "[remote rejected]", "pre-receive hook declined")]
    public void The_pushed_refs_line_gives_its_flag_summary_and_reason(string line, char flag, string summary, string? reason)
    {
        PushRefStatus status = PushPorcelain.Parse(Porcelain(line), Ref).ShouldNotBeNull();

        (status.Flag, status.Summary, status.Reason).ShouldBe((flag, summary, reason));
    }

    [Fact]
    public void Another_refs_line_is_not_taken_for_the_pushed_one()
    {
        PushPorcelain.Parse(Porcelain("*\trefs/heads/other:refs/heads/other\t[new branch]"), Ref).ShouldBeNull();
    }

    [Fact]
    public void No_line_at_all_is_no_status()
    {
        PushPorcelain.Parse(string.Empty, Ref).ShouldBeNull();
    }

    [Theory]
    [InlineData("[rejected]", "non-fast-forward", PushCodes.RejectedNonFastForward)]
    [InlineData("[rejected]", "fetch first", PushCodes.RejectedNonFastForward)]
    [InlineData("[remote rejected]", "pre-receive hook declined", PushCodes.RejectedRemote)]
    [InlineData("[remote rejected]", "protected branch hook declined", PushCodes.RejectedRemote)]
    [InlineData("[remote failure]", "remote failed to report status", PushCodes.RejectedRemote)]
    [InlineData("[rejected]", "stale info", PushCodes.RejectedNonFastForward)]
    public void A_rejected_ref_gets_its_code_and_the_reason_git_gave(string summary, string reason, string code)
    {
        GitPushRefused refused = PushPorcelain.Refusal(new PushRefStatus('!', summary, reason), string.Empty);

        (refused.Code, refused.Reason).ShouldBe((code, reason));
    }

    [Theory]
    [InlineData("fatal: Authentication failed for 'https://github.com/a/b.git/'", PushCodes.AuthFailed)]
    [InlineData("fatal: could not read Username for 'https://github.com': terminal prompts disabled", PushCodes.AuthFailed)]
    [InlineData("git@github.com: Permission denied (publickey).\nfatal: Could not read from remote repository.", PushCodes.AuthFailed)]
    [InlineData("Host key verification failed.\nfatal: Could not read from remote repository.", PushCodes.AuthFailed)]
    [InlineData("fatal: unable to access 'https://x/': The requested URL returned error: 403", PushCodes.AuthFailed)]
    [InlineData("fatal: '/nowhere/remote.git' does not appear to be a git repository\nfatal: Could not read from remote repository.", PushCodes.Unreachable)]
    [InlineData("ssh: Could not resolve hostname nohost: Name or service not known\nfatal: Could not read from remote repository.", PushCodes.Unreachable)]
    [InlineData("fatal: unable to access 'https://x/': Could not resolve host: x", PushCodes.Unreachable)]
    [InlineData("fatal: unable to access 'https://x/': Failed to connect to x port 443: Connection refused", PushCodes.Unreachable)]
    [InlineData("error: failed to push some refs to '/tmp/remote.git'", PushCodes.Failed)]
    [InlineData("", PushCodes.Failed)]
    public void A_failure_with_no_refs_line_is_coded_from_gits_words(string error, string code)
    {
        PushPorcelain.Refusal(status: null, error).Code.ShouldBe(code);
    }

    [Theory]
    [InlineData("remote: sh: 1: gpg: not found\n", false)]
    [InlineData("remote: error: cannot run gpg\nerror: cannot run ssh: No such file or directory\n", true)]
    [InlineData("sh: 1: git-lfs: not found\n", true)]
    public void A_program_the_remote_did_not_find_is_not_one_saffron_left_out(string errorText, bool leftOut) =>
        new GitRun(1, [], errorText, TimedOut: false, OutputTooLarge: false) { PathShortened = true }.ProgramLeftOut.ShouldBe(leftOut);

    [Theory]
    [InlineData("remote: Permission denied to read the wiki\nerror: failed to push some refs to '/tmp/r.git'")]
    [InlineData("remote: Could not resolve host: ci.internal\nerror: failed to push some refs to '/tmp/r.git'")]
    public void What_the_remote_printed_does_not_choose_the_code(string error)
    {
        PushPorcelain.Refusal(status: null, error).Code.ShouldBe(PushCodes.Failed);
    }

    private static readonly PushDestination Destination = new("origin", "saffron/tidy-0193a6", "saffron/tidy-0193a6", UpstreamSet: false, new string('a', 40), DestinationKnown: false, CommitsAhead: null);

    [Fact]
    public void A_ref_git_shows_as_made_is_reported_pushed_even_when_git_then_exits_non_zero()
    {
        GitRun run = new(1, System.Text.Encoding.UTF8.GetBytes(Porcelain("*\t" + Ref + "\t[new branch]")), "error: could not write config", TimedOut: false, OutputTooLarge: false);

        GitTool.PushResult(run, Destination, hooksRan: false, setUpstream: true).ShouldBe(
            new GitPushed("origin", "saffron/tidy-0193a6", "saffron/tidy-0193a6", new string('a', 40), PushedAs.Created, HooksRan: false, SetUpstream: true));
    }

    [Fact]
    public void A_run_that_timed_out_with_no_refs_line_is_timed_out()
    {
        GitPushOutcome outcome = GitTool.PushResult(new GitRun(-1, [], string.Empty, TimedOut: true, OutputTooLarge: false), Destination, hooksRan: false, setUpstream: false);

        outcome.ShouldBe(new GitPushRefused(PushCodes.TimedOut, Reason: null));
    }

    [Theory]
    [InlineData("fatal: unable to access 'https://ada:s3cret@example.com/r.git/': error", "unable to access 'https://example.com/r.git/': error")]
    [InlineData("fatal: Authentication failed for 'https://ghp_token123@github.com/a/b.git/'", "Authentication failed for 'https://github.com/a/b.git/'")]
    [InlineData("fatal: Authentication failed for 'https://ada:p@ss@github.com/a/b.git/'", "Authentication failed for 'https://github.com/a/b.git/'")]
    [InlineData("fatal: could not read from 'ssh://git@host.example/r.git'", "could not read from 'ssh://host.example/r.git'")]
    [InlineData("fatal: Could not read from remote repository.", "Could not read from remote repository.")]
    public void A_reason_has_no_user_name_or_password_from_a_url(string error, string reason)
    {
        PushPorcelain.Refusal(status: null, error).Reason.ShouldBe(reason);
    }

    [Theory]
    [InlineData("fatal: unable to access 'https://ada\r:s3cret@example.com/r.git/': error", "unable to access 'https://example.com/r.git/': error")]
    [InlineData("fatal: unable to access 'https://ada:s3c\u200Bret@example.com/r.git/': error", "unable to access 'https://example.com/r.git/': error")]
    [InlineData("fatal: unable to access 'https://ada:s3cret\u0007@example.com/r.git/': error", "unable to access 'https://example.com/r.git/': error")]
    public void A_hidden_character_inside_the_user_info_does_not_keep_the_password(string error, string reason)
    {
        // Infosec over feature 0035, L-2: characters that draw as nothing are dropped before the user information is looked for.
        PushPorcelain.Refusal(status: null, error).Reason.ShouldBe(reason);
    }

    [Theory]
    [InlineData("fatal: unable to access 'https://example.com/r.git?access_token=abc123&x=1': 403", "unable to access 'https://example.com/r.git?access_token=***&x=1': 403")]
    [InlineData("fatal: unable to access 'https://example.com/r?X-Amz-Signature=f00&api_key=k3y': 403", "unable to access 'https://example.com/r?X-Amz-Signature=***&api_key=***': 403")]
    [InlineData("fatal: unable to access 'https://example.com/r#secret=s1;password=p2': 403", "unable to access 'https://example.com/r#secret=***;password=***': 403")]
    [InlineData("fatal: unable to access 'https://example.com/r?ref=main&page=2': 404", "unable to access 'https://example.com/r?ref=main&page=2': 404")]
    public void A_query_or_fragment_value_named_as_a_token_key_signature_secret_or_password_is_hidden(string error, string reason)
    {
        PushPorcelain.Refusal(status: null, error).Reason.ShouldBe(reason);
    }

    [Fact]
    public void A_rejected_refs_reason_is_cleaned_the_same_way()
    {
        PushPorcelain.Refusal(new PushRefStatus('!', "[remote rejected]", "see https://u:p@host/x"), string.Empty).Reason.ShouldBe("see https://host/x");
    }

    [Fact]
    public void A_long_reason_is_cut_to_the_bound()
    {
        string reason = PushPorcelain.Refusal(status: null, "fatal: " + new string('x', 1000)).Reason.ShouldNotBeNull();

        reason.Length.ShouldBe(PushCodes.MostReasonCharacters);
        reason.ShouldEndWith("…");
    }

    [Fact]
    public void A_url_cut_by_the_bound_still_has_no_password()
    {
        string error = "fatal: " + new string('x', 280) + " https://ada:s3cret-password-long@example.com/r.git";

        PushPorcelain.Refusal(status: null, error).Reason.ShouldNotBeNull().ShouldNotContain("s3cret");
    }
}
