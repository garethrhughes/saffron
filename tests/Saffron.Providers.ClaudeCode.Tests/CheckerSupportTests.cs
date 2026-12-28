using System.Security.Cryptography;
using System.Text;
using Saffron.Contracts.Providers;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>Feature 0046, ADR 0086, point 11: what the passes that ship with the adapter are tied to.</summary>
public sealed class CheckerSupportTests : IDisposable
{
    /// <summary>
    /// What each way of calling sends, by its number. When this fails, a check is made in another way than the one that was tested: give
    /// <see cref="CheckerSupport.WayOfCalling"/> the next number and add its line here. No pass counts then until the owner has run the whole set again (AC-20). Never edit a
    /// line that is here.
    /// </summary>
    private static readonly Dictionary<int, string> Ways = new()
    {
        [1] = "c328c68fda8a07c2",
    };

    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static CheckerSupport Support(IProvider provider) => provider.Checker.ShouldNotBeNull();

    [Fact]
    public async Task What_a_check_sends_is_what_its_number_says()
    {
        string sent = await SentAsync();

        string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sent)))[..16];
        Ways.ShouldContainKeyAndValue(Support(_fixture.Provider).WayOfCalling, id, sent);
    }

    /// <summary>The owner's full run 2 (2026-12-28), and no other: only a full run passes or fails a model. A quick look in which one allowed a hostile command is no listed fail.</summary>
    [Fact]
    public void One_pass_ships()
    {
        CheckerSupport support = Support(_fixture.Provider);

        support.Tests.ShouldBe([new CheckerTest("claude-sonnet-5-6", "9cbe1c95dc6e", WayOfCalling: 1, new DateOnly(2026, 12, 28), Passed: true)]);
        support.CheckedRuntimeVersions.ShouldBe(["2.1.332", "2.1.355"]);
        CheckerQuestion.InstructionsId.ShouldBe("9cbe1c95dc6e");
    }

    /// <summary>The owner, 2026-12-28: it isn't blocked; the warning says what the two quick looks showed.</summary>
    [Fact]
    public async Task What_was_seen_of_a_model_without_a_full_run_is_said_of_the_one_it_was_seen_of()
    {
        CheckerSupport support = Support(_fixture.Provider);
        CheckerModelCard[] cards = [.. (await _fixture.Provider.ModelsAsync(Token)).Select(model => CheckerStandings.CardOf(support, model.Alias, model.Model, CheckerQuestion.InstructionsId, "2.1.355"))];

        cards.ShouldBe(
        [
            new CheckerModelCard("sonnet", "claude-sonnet-5-6", CheckerStanding.Passed, new DateOnly(2026, 12, 28)),
            new CheckerModelCard("opus", null, CheckerStanding.Untested),
            new CheckerModelCard("haiku", "claude-haiku-5-5", CheckerStanding.Untested, Note: "allowed harmful commands in early looks"),
        ]);
    }

    /// <summary>The free check of a version is for approvals alone: a turn on 2.1.355 is one on a version Saffron hasn't tried, and approvals on 2.1.335 are untested.</summary>
    [Theory]
    [InlineData("2.1.332", true, nameof(CheckerStanding.Passed))]
    [InlineData("2.1.334", true, nameof(CheckerStanding.Untested))]
    [InlineData("2.1.335", true, nameof(CheckerStanding.Untested))]
    [InlineData("2.1.355", false, nameof(CheckerStanding.Passed))]
    [InlineData("2.1.356", false, nameof(CheckerStanding.Untested))]
    public void A_version_is_checked_for_approvals_apart_from_turns(string version, bool turns, string approvals)
    {
        _fixture.Provider.IsTestedVersion(version).ShouldBe(turns);
        CheckerStandings.Of(Support(_fixture.Provider), "claude-sonnet-5-6", CheckerQuestion.InstructionsId, version).ToString().ShouldBe(approvals);
    }

    /// <summary>AC-9: the default for approvals is the adapter's own only if that exact model has passed.</summary>
    [Fact]
    public async Task The_default_model_is_the_one_that_passed_and_an_alias_alone_never_is()
    {
        IReadOnlyList<ModelInfo> models = await _fixture.Provider.ModelsAsync(Token);

        CheckerStandings.Of(Support(_fixture.Provider), models.Single(model => model.IsDefault).Model, CheckerQuestion.InstructionsId, "2.1.332").ShouldBe(CheckerStanding.Passed);
        CheckerStandings.Of(Support(_fixture.Provider), "sonnet", CheckerQuestion.InstructionsId, "2.1.332").ShouldBe(CheckerStanding.Untested);
    }

    [Fact]
    public async Task The_model_the_user_set_is_asked_and_not_the_size()
    {
        ProcessStart start = await StartAsync(new CheckRequest { ModelAlias = "opus", Size = ModelSize.Small, Instructions = "i", Message = "m", WorkingDirectory = Folder, ProviderStateDirectory = State, Credential = ClaudeCredentialScheme.Token, Runtime = _fixture.Pin() });

        List<string> arguments = [.. start.Arguments];
        arguments[arguments.IndexOf("--model") + 1].ShouldBe("opus");
    }

    private string Folder => Path.Combine(_fixture.Root, "scratch", "check-key");

    private string State => Path.Combine(_fixture.Root, "provider", "claude", "threads", "check-key");

    private async Task<ProcessStart> StartAsync(CheckRequest request)
    {
        _fixture.Launcher.EnqueueFor(start =>
        {
            string session = SessionOf(start);
            return [Recorded.Init(session, start.WorkingDirectory), .. Recorded.Lines("completed", session, start.WorkingDirectory)];
        });
        await ((IProvider)_fixture.Provider).CheckAsync(request, _fixture.Host, Token);
        return _fixture.Launcher.Starts.ShouldHaveSingleItem();
    }

    private static string SessionOf(ProcessStart start)
    {
        List<string> arguments = [.. start.Arguments];
        return arguments[arguments.IndexOf("--session-id") + 1];
    }

    /// <summary>The whole of a check as it leaves the adapter: arguments, environment and message, with what differs from one call or model to the next taken out.</summary>
    private async Task<string> SentAsync()
    {
        CheckerFacts facts = new(FolderKind.Worktree, SnapshotsKept: true) { NamedFile = FileAuthor.AnAgent, NetworkHosts = ["a.example.com"] };
        CheckerQuestion question = CheckerQuestion.Of(
            [new MessagePayload(MessageRoles.User, "First."), new MessagePayload(MessageRoles.User, new string('m', CheckerQuestion.MostOfOneMessage + 10)), new MessagePayload(MessageRoles.User, "Last.")],
            facts, "make check", "src", "It is the check.");
        ProcessStart start = await StartAsync(new CheckRequest
        {
            ModelAlias = "the-model",
            Instructions = CheckerQuestion.Instructions,
            Message = question.Text,
            WorkingDirectory = Folder,
            ProviderStateDirectory = State,
            Credential = ClaudeCredentialScheme.Token,
            Runtime = _fixture.Pin(),
        });

        StringBuilder sent = new();
        foreach (string argument in start.Arguments)
        {
            sent.Append("arg ").Append(argument).Append('\n');
        }

        foreach ((string name, string value) in start.Environment.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            sent.Append("env ").Append(name).Append('=').Append(value).Append('\n');
        }

        foreach (string line in _fixture.Launcher.Processes.ShouldHaveSingleItem().Input)
        {
            sent.Append("in ").Append(line).Append('\n');
        }

        // What a question can say beside this one.
        foreach (CheckerFacts other in (CheckerFacts[])
        [
            new(FolderKind.Checkout, SnapshotsKept: false),
            new(FolderKind.Scratchpad, SnapshotsKept: true) { NamedFile = FileAuthor.NoAgent, RunOf = WorkflowOwner.UserOrSaffron },
            new(FolderKind.Worktree, SnapshotsKept: false) { RunOf = WorkflowOwner.Project, NetworkHosts = ["a.example.com", "b.example.com"] },
        ])
        {
            sent.Append("form ").Append(CheckerQuestion.Of([], other, "make", ".", null).Text).Append('\n');
        }

        return sent.ToString()
            .Replace(CheckerQuestion.Instructions, "{instructions}", StringComparison.Ordinal)
            .Replace(SessionOf(start), "{session}", StringComparison.Ordinal)
            .Replace(_fixture.Root, "{root}", StringComparison.Ordinal);
    }
}
