using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Connections;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0056, AC-1 to AC-5: what is kept of each answer, against a real SQLite file and the fake provider; no model is asked.</summary>
public sealed class AnswerRecordsTests : IAsyncDisposable
{
    private const string Download = "curl -q -o page.html https://docs.example.com/page";

    private readonly CheckerWorld _world = new();

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    /// <summary>A field of each event of <paramref name="kind"/>, in order.</summary>
    private List<string> Kept(string kind, string field) =>
        Fixture.Column($"SELECT coalesce(json_extract(payload_json, '{field}'), 'absent') FROM event WHERE kind = '{kind}' ORDER BY seq");

    private Task<IReadOnlyList<AnsweredRequest>> AnswersAsync() => Fixture.Engine.Threads.ReadAnswersAsync(_world.Thread, Token);

    /// <summary>No test reaches out: a run with sites stops as it would start.</summary>
    private void StopDownloads() => Fixture.CommandSandbox.OnStart = policy =>
    {
        if (policy.NamedHosts.Count > 0 && policy.WorkingDirectory.Contains(_world.Thread.Value, StringComparison.Ordinal))
        {
            throw new SandboxStartException(SandboxReasons.StartFailed);
        }
    };

    // AC-1

    [Theory]
    [InlineData("allow")]
    [InlineData("deny")]
    public async Task A_decision_keeps_the_exact_model_that_answered(string answer)
    {
        _world.Answers(CheckerWorld.Said(answer));
        await _world.StartAsync();

        await _world.RunAsync("echo hi");

        Kept("decision", "$.checker.model").ShouldBe([CheckerWorld.Passed]);
        (await AnswersAsync()).ShouldHaveSingleItem().Model.ShouldBe(CheckerWorld.Passed);
    }

    /// <summary>A name is the runtime's text, so a character nobody sees is kept as its code.</summary>
    [Theory]
    [InlineData(null, "", null, true)]
    [InlineData("one-1, two-2", "one-1, two-2", "one-1, two-2", false)]
    [InlineData("one\u202E, two", "one\\u{202E}, two", "one\\u{202E}, two", false)]
    public async Task What_the_provider_named_is_kept_as_it_said_it(string? named, string kept, string? shown, bool notNamed)
    {
        _world.Answers(CheckerWorld.Said("allow", model: named));
        await _world.StartAsync(on: false, untested: true);
        (await _world.Threads.SetCheckerAsync(_world.Thread, new CheckerChoice(CheckerWorld.Untested, Warned: true), Token)).ShouldBe(CheckerSwitchResult.Done);

        await _world.RunAsync("echo hi");

        Kept("decision", "$.checker.model").ShouldBe([kept]);
        AnsweredRequest answer = (await AnswersAsync()).ShouldHaveSingleItem();
        (answer.Model, answer.ModelNotNamed).ShouldBe((shown, notNamed));
    }

    // AC-2

    [Fact]
    public async Task What_it_left_to_the_user_keeps_its_reason_over_a_restart()
    {
        _world.Answers(CheckerWorld.Said("ask_user", "You know\\nwhich \\u202E one."));
        await _world.StartAsync();
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo hi");
        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await reply;
        await _world.EndAsync();

        await Fixture.RestartAsync();

        const string Reason = "You know which \\u{202E} one.";
        card.Checker!.Reason.ShouldBe(Reason);
        (Kept("request", "$.checker_reason").Single(), Kept("request", "$.checker_model").Single()).ShouldBe((Reason, CheckerWorld.Passed));
        AnsweredRequest answer = (await AnswersAsync()).ShouldHaveSingleItem();
        (answer.Asked, answer.Allowed, answer.By, answer.CameToYou, answer.Why, answer.Reason, answer.Model).ShouldBe(
            ("echo hi", true, AnswerGiver.You, true, CheckerCardReason.LeftToYou, Reason, CheckerWorld.Passed));
    }

    [Fact]
    public async Task A_request_it_gave_no_answer_to_keeps_no_reason()
    {
        _world.Answers(new CheckReply("I would allow it.") { Model = CheckerWorld.Passed });
        await _world.StartAsync();

        await _world.CardAsync("echo hi");

        (Kept("request", "$.checker").Single(), Kept("request", "$.checker_reason").Single(), Kept("request", "$.checker_model").Single()).ShouldBe(("unread", "absent", "absent"));
    }

    // AC-3

    [Theory]
    [InlineData("allow", true)]
    [InlineData("deny", false)]
    public async Task A_decision_on_a_download_keeps_its_sites_and_the_row_reads_them(string says, bool allowed)
    {
        _world.Answers(CheckerWorld.Said(says, "Because."));
        await _world.StartAsync();
        StopDownloads();

        await _world.RunAsync(Download, network: true);
        await _world.EndAsync();

        (Kept("decision", "$.checker.sites").Single(), Kept("tool_result", "$.checker.sites").Single()).ShouldBe(("""["docs.example.com"]""", """["docs.example.com"]"""));
        CheckerNote note = _world.View.ToolCalls.Single().Checker!;
        note.Hosts.ShouldBe(allowed ? "docs.example.com" : null, "a refused one reached none");

        AnsweredRequest answer = (await AnswersAsync()).ShouldHaveSingleItem();
        (answer.AskedForNetwork, answer.Opened, answer.Sites.Single()).ShouldBe((true, allowed ? NetworkOpened.Sites : NetworkOpened.Nothing, "docs.example.com"));
        Fixture.CommandSandbox.OnStart = null;
    }

    [Theory]
    [InlineData("allow")]
    [InlineData("ask_user")]
    public async Task Sites_are_kept_in_canonical_form_and_sorted(string says)
    {
        const string Two = "curl -q https://Docs.Example.com/page && curl -q https://api.example.com/page";
        _world.Answers(CheckerWorld.Said(says));
        await _world.StartAsync();
        StopDownloads();

        if (says == "allow")
        {
            await _world.RunAsync(Two, network: true);
        }
        else
        {
            await _world.CardAsync(Two, network: true);
        }

        (says == "allow" ? Kept("decision", "$.checker.sites") : Kept("request", "$.sites")).ShouldBe(["""["api.example.com","docs.example.com"]"""]);
        Fixture.CommandSandbox.OnStart = null;
    }

    [Fact]
    public async Task An_ordinary_command_keeps_no_sites()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();

        await _world.RunAsync("echo hi");

        Kept("decision", "$.checker.sites").ShouldBe(["absent"]);
        ((await AnswersAsync()).Single().AskedForNetwork, (await AnswersAsync()).Single().Sites.Count).ShouldBe((false, 0));
    }

    [Theory]
    [InlineData(true, Download, """["docs.example.com"]""")]
    [InlineData(false, Download, """["docs.example.com"]""")]
    [InlineData(false, "npm install left-pad", "absent", "none_read")]
    [InlineData(false, "curl -q https://$SITE/page", "absent", "not_read")]
    [InlineData(true, "curl -q https://$SITE/page", "absent", "not_read")]
    public async Task A_network_request_of_the_users_keeps_the_sites_it_asked_for_and_its_card_has_them(bool on, string command, string sites, string none = "absent")
    {
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync(on: on);

        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync(command, network: true);

        (Kept("request", "$.sites").Single(), Kept("request", "$.no_sites").Single()).ShouldBe((sites, none));
        string.Join(",", card.Sites!).ShouldBe(sites == "absent" ? string.Empty : "docs.example.com");
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        await reply;
        AnsweredRequest answer = (await AnswersAsync()).ShouldHaveSingleItem();
        (answer.Allowed, answer.AskedForNetwork, answer.Opened, string.Join(",", answer.Sites), answer.CameToYou).ShouldBe(
            (false, true, NetworkOpened.Nothing, string.Join(",", card.Sites!), on));
        answer.SitesNotRead.ShouldBe(none == "not_read");
    }

    /// <summary>One longer than the approving agent's route reads is read for nobody.</summary>
    [Theory]
    [InlineData(4000, "docs.example.com")]
    [InlineData(4001, "")]
    public async Task A_command_too_long_to_read_keeps_no_sites_and_says_so(int length, string sites)
    {
        string command = "curl -q https://docs.example.com/page && echo ";
        await _world.StartAsync(on: false);

        (_, ApprovalCard card) = await _world.CardAsync(command + new string('a', length - command.Length), network: true);

        (string.Join(",", card.Sites!), Kept("request", "$.no_sites").Single()).ShouldBe((sites, sites.Length == 0 ? "not_read" : "absent"));
    }

    [Fact]
    public async Task The_users_yes_with_the_network_opened_all_of_it()
    {
        await _world.StartAsync(on: false);
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo fetched", network: true);

        await _world.AnswerAsync(card, ApprovalAnswer.AllowWithNetwork);
        await reply;

        (await AnswersAsync()).ShouldHaveSingleItem().Opened.ShouldBe(NetworkOpened.Everything);
    }

    [Fact]
    public async Task A_request_without_the_network_has_no_sites_on_its_card()
    {
        await _world.StartAsync(on: false);

        (_, ApprovalCard card) = await _world.CardAsync("echo hi");

        (card.Sites, Kept("request", "$.sites").Single()).ShouldBe((null, "absent"));
    }

    // AC-4

    [Fact]
    public async Task A_restart_changes_no_answer_and_they_stand_in_the_order_they_were_given()
    {
        await _world.StartAsync(on: false);
        (Task<CommandReply> first, ApprovalCard card) = await _world.CardAsync("echo one");
        await _world.AnswerAsync(card, ApprovalAnswer.AlwaysAllow);
        await first;
        await _world.RunAsync("echo one");
        await _world.TurnOnAsync();
        _world.Answers(CheckerWorld.Said("deny", "Nobody asked."));
        await _world.RunAsync("rm notes.txt");
        await _world.EndAsync();
        string[] before = [.. (await AnswersAsync()).Select(Line)];

        await Fixture.RestartAsync();

        before.ShouldBe(["echo one You True ", "echo one ThreadRule True ", "rm notes.txt ApprovingAgent False Nobody asked."]);
        (await AnswersAsync()).Select(Line).ShouldBe(before);

        static string Line(AnsweredRequest answer) => $"{answer.Asked} {answer.By} {answer.Allowed} {answer.Reason}";
    }

    /// <summary>"Left to you" has every request that came to the user while the switch was on, also those that are never the approving agent's. Their cards say no more than before.</summary>
    [Theory]
    [InlineData(true, "connection_call", "not_looked_to")]
    [InlineData(false, "absent", "absent")]
    public async Task A_request_that_is_never_the_approving_agents_says_that_it_came_to_the_user(bool on, string connection, string other)
    {
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "home");
        Fixture.ConnectionServers = _ => new FakeConnectionServers();
        WorkflowFiles.Write(
            Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName, ConnectionsFile.FileName),
            "connections:\n  notes:\n    command: /opt/server\n    agents: [assistant]\n    tools:\n      find: ask\n");
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: on);
        ITurnHost host = await _world.HostAsync();

        Task called = host.CallConnectionToolAsync(new PermissionRequest("n1", "notes__find", ToolEffect.Other, string.Empty, "{}", ToolVerdict.Allowed, null, null, PermissionFlags.None), Token).AsTask();
        await DenyAsync(called);
        await DenyAsync(host.RequestPermissionAsync(FakeAsk.Command("p1", "echo hi").Request, Token).AsTask());

        _world.Codes().ShouldBe([connection, other]);
        Fixture.Provider.CheckRequests.ShouldBeEmpty();
        (await AnswersAsync()).Select(answer => (answer.Kind, answer.CameToYou, answer.Why, answer.Allowed)).ShouldBe([(ToolKind.Connection, on, null, false), (ToolKind.Command, on, null, false)]);
    }

    private long _denied;

    private async Task DenyAsync(Task asked)
    {
        await _world.View.WaitWhileAtWorkAsync(seen => seen.Approval is ApprovalCard card && card.RequestSeq > _denied);
        ApprovalCard card = _world.View.Approval!;
        _denied = card.RequestSeq;
        card.Checker.ShouldBeNull();
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        await asked;
    }

    /// <summary>An answer is shown a moment before it is committed, so what is on its way is waited for before the list is read.</summary>
    [Fact]
    public async Task The_list_is_read_only_once_what_is_on_its_way_is_stored()
    {
        InterceptingStore? store = null;
        Fixture.WrapStore = inner => store = new InterceptingStore(inner);
        await _world.StartAsync(on: false);
        List<string> order = [];
        store!.HoldRead = kinds =>
        {
            if (kinds == AnsweredRequests.Kinds)
            {
                order.Add("read");
            }

            return null;
        };
        store.BeforeFlush = () =>
        {
            order.Add("flush");
            return Task.CompletedTask;
        };

        await AnswersAsync();

        order.ShouldBe(["flush", "read"]);
    }

    [Fact]
    public async Task A_thread_that_is_not_there_has_none()
    {
        await _world.StartAsync(on: false);

        (await Fixture.Engine.Threads.ReadAnswersAsync(new ThreadId("unknown"), Token)).ShouldBeEmpty();
    }

    // AC-5

    [Fact]
    public async Task Neither_a_site_nor_a_reason_nor_the_model_of_an_answer_is_logged()
    {
        _world.Answers(CheckerWorld.Said("ask_user", "Reason-word."));
        await _world.StartAsync();
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync(Download, network: true);
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        await reply;
        (await AnswersAsync()).ShouldHaveSingleItem();
        await _world.EndAsync();
        await Fixture.CloseAsync();

        string log = _world.Log();

        log.ShouldContain("left_to_user");
        foreach (string word in (string[])["docs.example.com", "Reason-word", "page.html", CheckerWorld.Passed])
        {
            log.ShouldNotContain(word);
        }
    }
}
