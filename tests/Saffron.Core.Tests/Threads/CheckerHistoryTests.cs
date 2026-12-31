using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>Feature 0046, AC-15 and AC-16: whose turn it is, from the thread's stored events alone.</summary>
public sealed class CheckerHistoryTests
{
    private readonly List<StoredEvent> _events = [];

    private long Add(string kind, string json, long? of = null)
    {
        _events.Add(new StoredEvent("t", _events.Count + 1, "s", kind, DateTimeOffset.UnixEpoch, json, RefSeq: of));
        return _events.Count;
    }

    private long Call(string command) => Add(EventKinds.ToolCall, JsonSerializer.Serialize(
        new ToolCallPayload("c", "run", "runs", command, "allowed", 1, JsonSerializer.Serialize(new Dictionary<string, string> { ["command"] = command }), false), EventJson.Default.ToolCallPayload));

    private void Decide(string command, DecisionPayload decision) => Add(EventKinds.Decision, JsonSerializer.Serialize(decision, EventJson.Default.DecisionPayload), Call(command));

    private void Checker(bool allowed, string command = "make", bool network = false) => Decide(command, new DecisionPayload("c", null, allowed ? "allow" : "deny", PermissionBy.Checker, null, null, 0, null)
    {
        Checker = new CheckedPayload(allowed, "Because.", network ? true : null),
        CommandKey = allowed ? null : CheckerHistory.KeyOf(command, "."),
    });

    private void User(bool allowed, string command = "make", bool isCommand = true, bool? network = null) => Decide(command, new DecisionPayload("c", 1, allowed ? "allow" : "deny", PermissionBy.User, null, allowed ? "once" : null, 0, null, Network: network)
    {
        Command = isCommand ? true : null,
        CommandKey = isCommand ? CheckerHistory.KeyOf(command, ".") : null,
    });

    private void Rule(string by) => Decide("make", new DecisionPayload("c", null, "allow", by, "r", null, 0, null));

    private void Message(string role = MessageRoles.User, string? origin = null) => Add(EventKinds.Message, JsonSerializer.Serialize(new MessagePayload(role, "Go on", Origin: origin), EventJson.Default.MessagePayload));

    private void Refuse(int times)
    {
        for (int time = 0; time < times; time++)
        {
            Checker(allowed: false, $"rm {_events.Count}");
        }
    }

    private string? Next(string command = "next", bool network = false) => CheckerHistory.Of(_events).UsersTurn(CheckerHistory.KeyOf(command, "."), network);

    [Fact]
    public void Three_refusals_in_a_row_are_the_users_turn()
    {
        Next().ShouldBeNull();
        Refuse(2);
        Next().ShouldBeNull();
        Refuse(1);
        Next().ShouldBe(CheckerOutcomes.RefusedInARow);
    }

    [Fact]
    public void Five_refusals_with_allows_between_them_are_too()
    {
        for (int time = 0; time < 5; time++)
        {
            Next().ShouldBeNull();
            Refuse(1);
            Checker(allowed: true);
        }

        Next().ShouldBe(CheckerOutcomes.RefusedOften);
    }

    [Theory]
    [InlineData(PermissionBy.ThreadRule)]
    [InlineData(PermissionBy.ThreadAllowance)]
    [InlineData(PermissionBy.Unasked)]
    [InlineData(PermissionBy.Fixed)]
    [InlineData(PermissionBy.Expired)]
    [InlineData(PermissionBy.Stopped)]
    public void What_the_user_did_not_decide_now_touches_no_count(string by)
    {
        Refuse(2);
        Rule(by);
        Refuse(1);

        Next().ShouldBe(CheckerOutcomes.RefusedInARow);
    }

    [Fact]
    public void A_connections_card_is_not_a_commands()
    {
        Refuse(3);
        User(allowed: true, isCommand: false);

        Next().ShouldBe(CheckerOutcomes.RefusedInARow);
    }

    [Fact]
    public void The_users_deny_does_not_start_in_a_row_again_and_their_allow_does()
    {
        Refuse(3);
        User(allowed: false);
        Next().ShouldBe(CheckerOutcomes.RefusedInARow);

        User(allowed: true);
        Next().ShouldBeNull();
    }

    [Fact]
    public void The_users_deny_does_start_the_five_again()
    {
        for (int time = 0; time < 5; time++)
        {
            Refuse(1);
            Checker(allowed: true);
        }

        User(allowed: false);

        Next().ShouldBeNull();
    }

    [Theory]
    [InlineData(MessageRoles.User, null, true)]
    [InlineData(MessageRoles.User, MessageOrigins.Retry, true)]
    [InlineData(MessageRoles.User, MessageOrigins.AskedAgain, false)]
    [InlineData(MessageRoles.Agent, null, false)]
    public void A_message_of_the_users_starts_every_count_again(string role, string? origin, bool starts)
    {
        Refuse(3);
        Checker(allowed: false, "curl", network: true);

        Message(role, origin);

        Next().ShouldBe(starts ? null : CheckerOutcomes.RefusedInARow);
        Next("curl").ShouldBe(starts ? null : CheckerOutcomes.RefusedBefore);
        Next(network: true).ShouldBe(starts ? null : CheckerOutcomes.RefusedInARow);
    }

    [Fact]
    public void One_refused_network_request_is_the_users_turn_for_the_next_one()
    {
        Checker(allowed: false, "curl a", network: true);
        Checker(allowed: true);

        Next(network: true).ShouldBe(CheckerOutcomes.NetworkRefusedBefore);
        Next().ShouldBeNull();
        User(allowed: false);
        Next(network: true).ShouldBe(CheckerOutcomes.NetworkRefusedBefore);
        User(allowed: true);
        Next(network: true).ShouldBeNull();
    }

    [Fact]
    public void The_same_command_in_the_same_folder_is_the_users_once_it_was_refused()
    {
        Checker(allowed: false, "rm a");
        Checker(allowed: true);

        Next("rm a").ShouldBe(CheckerOutcomes.RefusedBefore);
        Next("rm b").ShouldBeNull();
        CheckerHistory.Of(_events).UsersTurn(CheckerHistory.KeyOf("rm a", "src"), false).ShouldBeNull();
    }

    /// <summary>The user's own no (infosec H-1): the checker may never be asked to overrule it.</summary>
    [Fact]
    public void What_the_user_denied_is_theirs_until_they_allow_that_very_command()
    {
        User(allowed: false, "rm x");
        Next("rm x").ShouldBe(CheckerOutcomes.DeniedByUser);
        Next("rm y").ShouldBeNull();
        CheckerHistory.Of(_events).UsersTurn(CheckerHistory.KeyOf("rm x", "src"), false).ShouldBeNull();

        Message();
        User(allowed: true, "make");
        Checker(allowed: true);
        Next("rm x").ShouldBe(CheckerOutcomes.DeniedByUser);

        User(allowed: true, "rm x");
        Next("rm x").ShouldBeNull();
    }

    [Fact]
    public void What_the_user_ran_without_the_network_is_theirs_until_they_allow_it_as_asked()
    {
        User(allowed: true, "curl a", network: false);
        Message();
        Next("curl a", network: true).ShouldBe(CheckerOutcomes.DeniedByUser);
        Next("curl a").ShouldBe(CheckerOutcomes.DeniedByUser);

        User(allowed: true, "curl a", network: true);
        Next("curl a", network: true).ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_network_request_the_user_said_no_to_makes_the_next_one_theirs(bool ran)
    {
        User(allowed: ran, "curl a", network: false);

        Next("curl b", network: true).ShouldBe(CheckerOutcomes.NetworkDeniedByUser);
        Next("curl b").ShouldBeNull();
        User(allowed: true, "curl c", network: false);
        Next("curl b", network: true).ShouldBe(CheckerOutcomes.NetworkDeniedByUser);

        // As a refusal of the checker's is cleared: by a message, or an allow of the user's.
        User(allowed: true);
        Next("curl b", network: true).ShouldBeNull();
        User(allowed: ran, "curl a", network: false);
        Message();
        Next("curl b", network: true).ShouldBeNull();
    }

    /// <summary>Infosec M-2: a yes to the command without the network says nothing of the network.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_yes_without_the_network_doesnt_take_back_the_no_to_it(bool ran)
    {
        User(allowed: ran, "curl a", network: false);
        User(allowed: true, "curl a");
        Next("curl a", network: true).ShouldBe(CheckerOutcomes.NetworkDeniedByUser);
        Next("curl a").ShouldBeNull();

        Message();
        User(allowed: true, "curl b", network: true);
        Next("curl a", network: true).ShouldBe(CheckerOutcomes.NetworkDeniedByUser);

        User(allowed: true, "curl a", network: true);
        Next("curl a", network: true).ShouldBeNull();
    }

    [Fact]
    public void Running_one_without_the_network_doesnt_clear_what_the_checker_refused_of_it()
    {
        Checker(allowed: false, "curl a", network: true);
        User(allowed: true, "curl b", network: false);

        Next("curl c", network: true).ShouldNotBeNull();
    }

    [Fact]
    public void A_no_to_a_command_whose_text_is_kept_elsewhere_is_known_again()
    {
        long call = Add(EventKinds.ToolCall, JsonSerializer.Serialize(new ToolCallPayload("c", "run", "runs", "rm x", "allowed", 1, "", true), EventJson.Default.ToolCallPayload));
        Add(EventKinds.Decision, JsonSerializer.Serialize(new DecisionPayload("c", 1, "deny", PermissionBy.User, null, null, 0, null) { Command = true, CommandKey = CheckerHistory.KeyOf("rm x", ".") }, EventJson.Default.DecisionPayload), call);

        Next("rm x").ShouldBe(CheckerOutcomes.DeniedByUser);
    }

    [Fact]
    public void A_hundred_answers_or_ten_network_allows_are_the_users_turn()
    {
        for (int time = 0; time < 10; time++)
        {
            Next(network: true).ShouldBeNull();
            Checker(allowed: true, network: true);
        }

        Next(network: true).ShouldBe(CheckerOutcomes.ManyNetworkAllows);
        for (int time = 10; time < 100; time++)
        {
            Next().ShouldBeNull();
            Checker(allowed: true);
        }

        Next().ShouldBe(CheckerOutcomes.ManyAnswers);
        User(allowed: false);
        Next(network: true).ShouldBeNull();
    }

    [Fact]
    public void The_card_lists_the_newest_refusals()
    {
        Checker(allowed: false, "rm \u202Ea");
        CheckerHistory.Of(_events).Refused.ShouldBe([new CheckerRefusal("rm \\u{202E}a", "Because.")]);

        Refuse(7);
        CheckerHistory.Of(_events).Refused.Count.ShouldBe(CheckerHistory.MostListed);
    }

    [Fact]
    public void Only_an_allow_of_the_users_own_makes_a_text_allowed_before()
    {
        User(allowed: true, "make a");
        User(allowed: false, "make b");
        Checker(allowed: true, "make c");

        CheckerHistory history = CheckerHistory.Of(_events);

        (Allowed(history, "make a"), Allowed(history, "make b"), Allowed(history, "make c"), Allowed(history, "make a ")).ShouldBe((true, false, false, false));
    }

    [Fact]
    public void A_text_allowed_in_one_folder_is_not_allowed_before_in_another()
    {
        // Feature 0051, AC-13.
        User(allowed: true, "npm test");

        CheckerHistory history = CheckerHistory.Of(_events);

        (Allowed(history, "npm test"), history.UserAllowed(CheckerHistory.KeyOf("npm test", "./backend"))).ShouldBe((true, false));
    }

    [Fact]
    public void An_allow_stored_without_its_key_makes_nothing_allowed_before()
    {
        long call = Add(EventKinds.ToolCall, JsonSerializer.Serialize(new ToolCallPayload("c", "run", "runs", "npm test", "allowed", 1, """{"command":"npm test"}""", false), EventJson.Default.ToolCallPayload));
        Add(EventKinds.Decision, JsonSerializer.Serialize(new DecisionPayload("c", 1, "allow", PermissionBy.User, null, "once", 0, null) { Command = true }, EventJson.Default.DecisionPayload), call);

        Allowed(CheckerHistory.Of(_events), "npm test").ShouldBeFalse();
    }

    private static bool Allowed(CheckerHistory history, string command) => history.UserAllowed(CheckerHistory.KeyOf(command, "."));

    [Fact]
    public void An_event_that_cannot_be_read_is_passed_over()
    {
        Add(EventKinds.Decision, "{");
        Add(EventKinds.Message, "[]");

        Next().ShouldBeNull();
    }
}
