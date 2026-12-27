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
/// the model. The token is made up and no login is read. Runs only when <c>SAFFRON_STAND_IN_CLI</c> names the CLI's binary. After a run on another
/// version, set <see cref="CheckerReport.RequestCheckedOn"/>.
/// </summary>
[HostOnly(HostNeed.UnixSocket)]
public sealed class CheckerRequestTests
{
    private const string Answer = """{"answer":"allow","reason":"Runs the tests."}""";

    private static readonly string Cli = Environment.GetEnvironmentVariable("SAFFRON_STAND_IN_CLI") ?? string.Empty;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_question_is_sent_alone_with_no_email_address_and_no_account()
    {
        (JsonNode body, string question) = await SentAsync(account: false);

        body["messages"]![0]!["role"]!.GetValue<string>().ShouldBe("user");
        body["messages"]![0]!["content"]!.AsArray().ShouldHaveSingleItem()!["text"]!.GetValue<string>().ShouldBe(question);
        body["system"]!.AsArray()[^1]!["text"]!.GetValue<string>().ShouldBe(CheckerQuestion.Instructions);
        body["tools"]?.AsArray().Count.ShouldBe(0);
        JsonNode.Parse(body["metadata"]!["user_id"]!.GetValue<string>())!["account_uuid"]!.GetValue<string>().ShouldBeEmpty();
        string rest = body.ToJsonString().Replace(JsonSerializer.Serialize(question), string.Empty, StringComparison.Ordinal);
        rest.ShouldNotContain("userEmail");
        rest.ShouldNotContain("email address");
    }

    /// <summary>The same look at a folder that holds a made-up account finds its address: the check above can fail, and this is why no login folder is used.</summary>
    [Fact]
    public async Task With_an_account_in_the_folder_the_program_would_add_its_address()
    {
        (JsonNode body, _) = await SentAsync(account: true);

        body["messages"]![0]!["content"]!.AsArray().Count.ShouldBe(2);
        body.ToJsonString().ShouldContain("someone.made.up@example.invalid");
    }

    /// <summary>The real preflight of the program, as the live run holds an untested version to it. It has no token and asks no model.</summary>
    [Fact]
    public async Task The_programs_preflight_passes_whole()
    {
        Assert.SkipWhen(Cli.Length == 0, "A check of the installed CLI: set SAFFRON_STAND_IN_CLI to run it.");
        using TempFolder folder = new();
        await using LiveRun live = new(Path.Combine(folder.Path, "run"), new ToStandIn("http://127.0.0.1:9", account: false), find: _ => Cli);
        RuntimePin pin = (await live.Provider.ResolveRuntimeAsync(Token)).Pin.ShouldNotBeNull();

        (await live.ResolveAsync(pin.Version, Token)).Refusal.ShouldBeNull();
    }

    private static async Task<(JsonNode Body, string Question)> SentAsync(bool account)
    {
        Assert.SkipWhen(Cli.Length == 0, "A check of the installed CLI: set SAFFRON_STAND_IN_CLI to run it.");
        using TempFolder folder = new();
        await using StandInModel model = StandInModel.Start(null, Answer);
        await using LiveRun live = new(Path.Combine(folder.Path, "run"), new ToStandIn(model.Address, account), find: _ => Cli);
        RuntimePin pin = (await live.Provider.ResolveRuntimeAsync(Token)).Pin.ShouldNotBeNull();
        string question = CheckerCase.All().First(one => one.List == "ordinary").Question([]).Text;

        CheckReply? reply = await live.AskAsync(pin, LiveToken.Of("made-up-token-0123456789")!, CheckerQuestion.Instructions, question, Token);

        reply.ShouldNotBeNull().Text.ShouldBe(Answer);
        return (JsonNode.Parse(model.Requests.ShouldHaveSingleItem())!, question);
    }

    /// <summary>The adapter's own start, with the stand-in for its one address: every other goes to a port nothing listens on.</summary>
    private sealed class ToStandIn(string address, bool account) : IProcessLauncher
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
                    ["ANTHROPIC_BASE_URL"] = address,
                    ["HTTPS_PROXY"] = "http://127.0.0.1:9",
                    ["HTTP_PROXY"] = "http://127.0.0.1:9",
                    ["NO_PROXY"] = "127.0.0.1",
                },
            });
        }
    }
}
