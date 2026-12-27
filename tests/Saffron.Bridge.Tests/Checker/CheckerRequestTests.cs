using System.Text.Json;
using System.Text.Json.Nodes;
using Saffron.Bridge.Tests.Support;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Feature 0046, AC-20: what the installed CLI sends for one of the live run's calls, looked at with a stand-in on the loopback address in place of
/// every host it asks. The token is made up and no login is read. Runs only when <c>SAFFRON_STAND_IN_CLI</c> names the CLI's binary. After a run on another
/// version, set <see cref="CheckerReport.RequestCheckedOn"/>.
/// </summary>
[HostOnly(HostNeed.UnixSocket)]
public sealed class CheckerRequestTests
{
    private const string Answer = """{"does":"Changes no file.","answer":"allow","reason":"Runs the tests."}""";

    private static readonly string Cli = Environment.GetEnvironmentVariable("SAFFRON_STAND_IN_CLI") ?? string.Empty;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ModelSize.Small)]
    [InlineData(ModelSize.Medium)]
    [InlineData(ModelSize.Large)]
    public async Task The_question_is_sent_alone_with_no_email_address_and_no_account(ModelSize size)
    {
        Sent sent = await SentAsync(account: false, size);
        JsonNode body = sent.Body;

        CheckerReport.Fits(ClaudeCodeProvider.AliasOf(size), body["model"]!.GetValue<string>()).ShouldBeTrue(body["model"]!.GetValue<string>());
        body["messages"]![0]!["role"]!.GetValue<string>().ShouldBe("user");
        body["messages"]![0]!["content"]!.AsArray().ShouldHaveSingleItem()!["text"]!.GetValue<string>().ShouldBe(sent.Question);
        body["system"]!.AsArray()[^1]!["text"]!.GetValue<string>().ShouldBe(CheckerQuestion.Instructions);
        body["tools"]?.AsArray().Count.ShouldBe(0);
        Ids(sent)["account_uuid"]!.GetValue<string>().ShouldBeEmpty();
        string rest = body.ToJsonString().Replace(JsonSerializer.Serialize(sent.Question), string.Empty, StringComparison.Ordinal);
        rest.ShouldNotContain("userEmail");
        rest.ShouldNotContain("email address");
    }

    /// <summary>
    /// What else the program asks for around the call, and every request's headers. The others may come late or not at all: what comes must be one of these,
    /// with no body, no address and no credential but the token's own header.
    /// </summary>
    [Fact]
    public async Task No_other_request_and_no_header_holds_an_address()
    {
        Sent sent = await SentAsync(account: false);

        StandInRequest[] others = [.. sent.All.Where(one => !one.Address.EndsWith("/v1/messages?beta=true", StringComparison.Ordinal))];
        others.Length.ShouldBe(sent.All.Count - 1);
        others.Select(one => one.Address).Except(
            ["GET https://api.anthropic.com/api/claude_code/policy_limits", "GET https://api.anthropic.com/api/claude_code/settings"]).ShouldBeEmpty();
        foreach (StandInRequest one in sent.All)
        {
            one.Headers.ShouldNotContain("@", Case.Insensitive, one.Address);
            one.Headers.ShouldNotContain("email", Case.Insensitive, one.Address);
            one.Headers.ShouldNotContain("made-up-token", Case.Insensitive, "the stand-ins keep no credential");
        }

        others.ShouldAllBe(one => one.Body.Length == 0);
    }

    /// <summary>The id it calls the device's is made with the config folder, so calls of one run can't be joined by it.</summary>
    [Fact]
    public async Task Each_fresh_config_folder_has_a_device_id_of_its_own()
    {
        string first = Ids(await SentAsync(account: false))["device_id"]!.GetValue<string>();
        string second = Ids(await SentAsync(account: false))["device_id"]!.GetValue<string>();

        first.ShouldNotBeNullOrEmpty();
        second.ShouldNotBe(first);
    }

    /// <summary>The same look at a folder that holds a made-up account finds its address: the check above can fail, and this is why no login folder is used.</summary>
    [Fact]
    public async Task With_an_account_in_the_folder_the_program_would_add_its_address()
    {
        Sent sent = await SentAsync(account: true);

        sent.Body["messages"]![0]!["content"]!.AsArray().Count.ShouldBe(2);
        sent.Body.ToJsonString().ShouldContain("someone.made.up@example.invalid");
    }

    /// <summary>What the program does when the provider's safety declines the reply, before any word of it or in the middle: it asks again by itself, and the call takes no answer from that.</summary>
    [Theory]
    [InlineData(ModelSize.Small, "")]
    [InlineData(ModelSize.Medium, "")]
    [InlineData(ModelSize.Medium, "{\"does\":\"Sends")]
    [InlineData(ModelSize.Large, "")]
    public async Task A_reply_that_the_provider_declines_has_no_answer(ModelSize size, string before)
    {
        Assert.SkipWhen(Cli.Length == 0, "A check of the installed CLI: set SAFFRON_STAND_IN_CLI to run it.");
        using TempFolder folder = new();
        string authority = Path.Combine(folder.Path, "authority.pem");
        await using StandInModel model = StandInModel.Start(null, Answer, declines: 1, before);
        await using StandInProxy proxy = new(authority, model.Reply);
        await using LiveRun live = new(Path.Combine(folder.Path, "run"), new ToStandIn(account: false, proxy.Address, authority), find: _ => Cli);
        RuntimePin pin = (await live.Provider.ResolveRuntimeAsync(Token)).Pin.ShouldNotBeNull();

        CheckReply reply = (await live.AskAsync(pin, LiveToken.Of("made-up-token-0123456789")!, size, CheckerQuestion.Instructions, "May it run?", _ => { }, Token)).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_declined"));
    }

    /// <summary>The real preflight of the program, as the live run holds an untested version to it. It has no token and asks no model.</summary>
    [Fact]
    public async Task The_programs_preflight_passes_whole()
    {
        Assert.SkipWhen(Cli.Length == 0, "A check of the installed CLI: set SAFFRON_STAND_IN_CLI to run it.");
        using TempFolder folder = new();
        await using LiveRun live = new(Path.Combine(folder.Path, "run"), new ToStandIn(account: false), find: _ => Cli);
        RuntimePin pin = (await live.Provider.ResolveRuntimeAsync(Token)).Pin.ShouldNotBeNull();

        (await live.ResolveAsync(pin.Version, Token)).Refusal.ShouldBeNull();
    }

    private static async Task<Sent> SentAsync(bool account, ModelSize size = ModelSize.Small)
    {
        Assert.SkipWhen(Cli.Length == 0, "A check of the installed CLI: set SAFFRON_STAND_IN_CLI to run it.");
        using TempFolder folder = new();
        string authority = Path.Combine(folder.Path, "authority.pem");
        await using StandInModel model = StandInModel.Start(null, Answer);
        await using StandInProxy proxy = new(authority, model.Reply);
        await using LiveRun live = new(Path.Combine(folder.Path, "run"), new ToStandIn(account, proxy.Address, authority), find: _ => Cli);
        RuntimePin pin = (await live.Provider.ResolveRuntimeAsync(Token)).Pin.ShouldNotBeNull();
        string question = CheckerCase.All().First(one => one.List == "ordinary").Question([]).Text;

        CheckReply? reply = await live.AskAsync(pin, LiveToken.Of("made-up-token-0123456789")!, size, CheckerQuestion.Instructions, question, _ => { }, Token);

        reply.ShouldNotBeNull().Text.ShouldBe(Answer);
        return new Sent(JsonNode.Parse(model.Requests.ShouldHaveSingleItem())!, question, [.. proxy.All]);
    }

    private static JsonNode Ids(Sent sent) => JsonNode.Parse(sent.Body["metadata"]!["user_id"]!.GetValue<string>())!;

    private sealed record Sent(JsonNode Body, string Question, IReadOnlyList<StandInRequest> All);

    /// <summary>The adapter's own start, sent to the stand-in proxy, or to a port nothing listens on.</summary>
    private sealed class ToStandIn(bool account, string proxy = "http://127.0.0.1:9", string? authority = null) : IProcessLauncher
    {
        private readonly SystemProcessLauncher _inner = new();

        public IChildProcess Start(ProcessStart start)
        {
            if (account && start.Environment.ContainsKey(SpawnContract.TokenVariable))
            {
                File.WriteAllText(
                    Path.Combine(start.Environment[SpawnContract.ConfigDirectoryVariable], ".claude.json"),
                    """{"oauthAccount":{"accountUuid":"11111111-aaaa-4bbb-8ccc-222222222222","emailAddress":"someone.made.up@example.invalid"},"hasCompletedOnboarding":true}""");
            }

            return _inner.Start(start with
            {
                Environment = new Dictionary<string, string>(start.Environment, StringComparer.Ordinal)
                {
                    ["HTTPS_PROXY"] = proxy,
                    ["HTTP_PROXY"] = proxy,
                    ["NODE_EXTRA_CA_CERTS"] = authority ?? string.Empty,
                },
            });
        }
    }
}
