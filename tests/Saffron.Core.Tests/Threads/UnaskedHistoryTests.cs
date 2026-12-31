using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>Feature 0056, AC-10, AC-10a and AC-10b: what a no of the user's or of the approving agent's keeps from running without asking, from the thread's stored events alone.</summary>
public sealed class UnaskedHistoryTests
{
    private const string Test = "dotnet test";

    private readonly List<StoredEvent> _events = [];
    private readonly Dictionary<long, IReadOnlyList<string>?> _commands = [];

    private long Add(string kind, string json, long? of = null)
    {
        _events.Add(new StoredEvent("t", _events.Count + 1, "s", kind, DateTimeOffset.UnixEpoch, json, RefSeq: of));
        return _events.Count;
    }

    private long Call(params string[] commands)
    {
        long call = Add(EventKinds.ToolCall, "{}");
        _commands[call] = commands;
        return call;
    }

    private void Decide(string command, DecisionPayload decision) => Add(EventKinds.Decision, JsonSerializer.Serialize(decision, EventJson.Default.DecisionPayload), Call(command));

    private static string Key(string command, string folder = "/w") => CheckerHistory.KeyOf(command, folder);

    private void User(bool allowed, string command = Test, bool? network = null, bool? step = null) =>
        Decide(command, new DecisionPayload("c1", 1, allowed ? "allow" : "deny", PermissionBy.User, null, allowed ? "once" : null, 0, null, Network: network) { Command = true, CommandKey = Key(command), Step = step });

    private void Checker(bool allowed, string command = Test, string rule = PermissionRules.EveryCommand) =>
        Decide(command, new DecisionPayload("c1", null, allowed ? "allow" : "deny", PermissionBy.Checker, rule, null, 0, null) { Checker = new CheckedPayload(allowed, "Because."), CommandKey = allowed ? null : Key(command) });

    private void Message(string role = MessageRoles.User, string? origin = null) =>
        Add(EventKinds.Message, JsonSerializer.Serialize(new MessagePayload(role, "Go on", Origin: origin), EventJson.Default.MessagePayload));

    private void Asked(string outcome, string step = "make check") =>
        Add(EventKinds.Request, JsonSerializer.Serialize(new RequestPayload("run-1", "run", "approval", PermissionRules.WorkflowRun, "none", null) { Checker = outcome }, EventJson.Default.RequestPayload), Call(step));

    /// <summary>The user's answer as it was stored before 2026-12-28: it doesn't say that it was a command's.</summary>
    private void Old(bool allowed, params string[] commands) =>
        Add(EventKinds.Decision, JsonSerializer.Serialize(new DecisionPayload("c1", 1, allowed ? "allow" : "deny", PermissionBy.User, null, null, 0, null), EventJson.Default.DecisionPayload), Call(commands));

    private Task<UnaskedHistory> FoldAsync(UnaskedHistory? from = null)
    {
        UnaskedHistory known = from ?? UnaskedHistory.Empty;
        return known.AfterAsync(
            [.. _events.Where(stored => stored.Seq > known.UpTo && UnaskedHistory.Kinds.Contains(stored.Kind))], _events.Count, call => Task.FromResult(_commands.GetValueOrDefault(call)), static _ => true);
    }

    private async Task<bool> RunsAsync(string command, UnaskedKind kind = UnaskedKind.BuildsAndTests, string folder = "/w") =>
        (await FoldAsync()).LetsRun(command, Key(command, folder), kind);

    [Fact]
    public async Task With_no_answer_yet_nothing_is_kept_back()
    {
        Message();
        Message(MessageRoles.Agent);

        (await RunsAsync(Test)).ShouldBeTrue();
        (await RunsAsync("bash -c x", UnaskedKind.ProjectCommand)).ShouldBeTrue();
        (await FoldAsync()).UpTo.ShouldBe(2);
    }

    /// <summary>AC-10: theirs until they allow it, whatever they say in between.</summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, false)]
    public async Task What_the_user_denied_or_ran_without_the_network_is_theirs_until_they_allow_it(bool allowed, bool? network)
    {
        User(allowed, network: network);
        Message();
        (await RunsAsync(Test)).ShouldBeFalse();
        (await RunsAsync(Test, folder: "/w/web")).ShouldBeTrue();

        User(allowed: true);
        (await RunsAsync(Test)).ShouldBeTrue();
    }

    /// <summary>AC-10a.</summary>
    [Theory]
    [InlineData("dotnet test ")]
    [InlineData("timeout 60 dotnet test")]
    [InlineData("dotnet test --no-build")]
    [InlineData("dotnet test | tail -5")]
    [InlineData("cd web && dotnet build")]
    [InlineData("bash -c x")]
    public async Task After_a_no_nothing_that_starts_one_of_its_programs_runs_until_an_allow_or_a_message(string another)
    {
        User(allowed: false);

        (await RunsAsync(another)).ShouldBeFalse();
        (await RunsAsync(Test, folder: "/w/web")).ShouldBeFalse();
        (await RunsAsync("npm test")).ShouldBeTrue();
        (await RunsAsync("cat a", UnaskedKind.Reading)).ShouldBeTrue();

        Message();
        (await RunsAsync(another)).ShouldBeTrue();
    }

    [Fact]
    public async Task An_allow_of_that_command_ends_it_and_of_another_doesnt()
    {
        User(allowed: false, "cat a");
        User(allowed: false, Test);

        User(allowed: true, "dotnet build");
        (await RunsAsync("dotnet pack")).ShouldBeFalse();
        User(allowed: true, Test);
        (await RunsAsync("dotnet pack")).ShouldBeTrue();
        (await RunsAsync("cat b", UnaskedKind.Reading)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("bash -c 'dotnet test'")]
    [InlineData(null)]
    public async Task After_a_no_to_what_cant_be_read_nothing_runs_unasked_until_then(string? command)
    {
        User(allowed: false, command ?? "gone");
        if (command is null)
        {
            _commands[1] = null;
        }

        (await RunsAsync("ls", UnaskedKind.Reading)).ShouldBeFalse();
        Message();
        (await RunsAsync("ls", UnaskedKind.Reading)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_no_to_what_starts_no_program_keeps_back_that_command_alone()
    {
        User(allowed: false, "echo hi");

        (await RunsAsync("echo hi", UnaskedKind.Reading)).ShouldBeFalse();
        (await RunsAsync("echo ho", UnaskedKind.Reading)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_no_to_several_lines_is_one_to_each_of_them()
    {
        long call = Call("dotnet test", "npm test");
        DecisionPayload no = new("run-1", 1, "deny", PermissionBy.User, null, null, 0, null) { Command = true, CommandKeys = [Key("dotnet test", "/w/api"), Key("npm test", "/w/web")] };
        Add(EventKinds.Decision, JsonSerializer.Serialize(no, EventJson.Default.DecisionPayload), call);

        (await RunsAsync("npm run lint")).ShouldBeFalse();
        (await RunsAsync("dotnet build")).ShouldBeFalse();
        Message();
        (await RunsAsync("npm test", folder: "/w/web")).ShouldBeFalse();
        (await RunsAsync("npm test")).ShouldBeTrue();
    }

    /// <summary>AC-10b.</summary>
    [Fact]
    public async Task After_a_refusal_builds_tests_and_listed_commands_are_looked_at_again_until_one_is_allowed()
    {
        Checker(allowed: false, "rm -rf x");

        (await RunsAsync(Test)).ShouldBeFalse();
        (await RunsAsync("make check", UnaskedKind.ProjectCommand)).ShouldBeFalse();
        (await RunsAsync("ls", UnaskedKind.Reading)).ShouldBeTrue();

        Checker(allowed: true, "curl x");
        (await RunsAsync(Test)).ShouldBeFalse();
        Checker(allowed: true, Test, PermissionRules.Network);
        (await RunsAsync(Test)).ShouldBeFalse();
        Checker(allowed: true, Test);
        (await RunsAsync(Test)).ShouldBeTrue();

        Asked(CheckerOutcomes.RefusedStep);
        (await RunsAsync(Test)).ShouldBeFalse();
        Checker(allowed: true, "make check", PermissionRules.ProjectCommand);
        (await RunsAsync(Test)).ShouldBeTrue();
    }

    /// <summary>Code review of d05a2809, M1: what the model refused stays looked at itself, whatever else it allows, until the user allows that or sends a message.</summary>
    [Theory]
    [InlineData("dotnet test evil", nameof(UnaskedKind.BuildsAndTests), false)]
    [InlineData("make check", nameof(UnaskedKind.ProjectCommand), false)]
    [InlineData("cat evil", nameof(UnaskedKind.Reading), false)]
    [InlineData("make check", nameof(UnaskedKind.ProjectCommand), true)]
    public async Task A_refused_command_doesnt_run_once_the_model_allows_another(string refused, string of, bool asStep)
    {
        UnaskedKind kind = Enum.Parse<UnaskedKind>(of);

        void Refuse()
        {
            if (asStep)
            {
                Asked(CheckerOutcomes.RefusedStep, refused);
            }
            else
            {
                Checker(allowed: false, refused);
            }
        }

        Refuse();
        Checker(allowed: true, "dotnet build");
        (await RunsAsync(refused, kind)).ShouldBeFalse();
        (await RunsAsync(Test)).ShouldBeTrue();
        User(allowed: true, "npm test");
        (await RunsAsync(refused, kind)).ShouldBeFalse();
        User(allowed: true, refused);
        (await RunsAsync(refused, kind)).ShouldBeTrue();

        Refuse();
        Checker(allowed: true, "dotnet build");
        (await RunsAsync(refused, kind)).ShouldBeFalse();
        Message();
        (await RunsAsync(refused, kind)).ShouldBeTrue();
    }

    /// <summary>Infosec on e47f96a0: nobody can tell which command it was, so nothing runs unasked, whatever the model allows.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_step_whose_text_isnt_to_hand_keeps_everything_back_until_a_message_or_their_yes_to_it(bool byMessage)
    {
        Asked(CheckerOutcomes.RefusedStep);
        long step = _events[^1].RefSeq!.Value;
        _commands[step] = null;
        Checker(allowed: true, "dotnet build");
        User(allowed: true, "npm test");
        (await RunsAsync("ls", UnaskedKind.Reading)).ShouldBeFalse();
        UnaskedHistory before = await FoldAsync();

        if (byMessage)
        {
            Message();
        }
        else
        {
            DecisionPayload yes = new("run-1", 1, "allow", PermissionBy.User, null, "once", 0, null) { Command = true, CommandKey = Key("make check"), Step = true };
            Add(EventKinds.Decision, JsonSerializer.Serialize(yes, EventJson.Default.DecisionPayload), step);
        }

        (await FoldAsync(before)).LetsRun("ls", Key("ls"), UnaskedKind.Reading).ShouldBeTrue();
        before.LetsRun("ls", Key("ls"), UnaskedKind.Reading).ShouldBeFalse();
    }

    /// <summary>AC-10a: a program that no list holds may start the build its words name.</summary>
    [Fact]
    public async Task A_no_to_what_may_start_a_build_keeps_that_build_back()
    {
        User(allowed: false, "runner dotnet test");

        (await RunsAsync("dotnet build")).ShouldBeFalse();
        (await RunsAsync("npm test")).ShouldBeTrue();
    }

    /// <summary>Infosec on e47f96a0: a no the store may have lost counts as a stored one does, by its programs until a message and by itself until they allow it.</summary>
    [Fact]
    public async Task A_no_kept_in_memory_holds_back_its_programs_until_a_message_and_itself_after_it()
    {
        UnaskedHistory history = await FoldAsync();
        Dictionary<string, DenialInMemory> Denied(params string[] commands) => new() { [Key(Test)] = new(1, UnaskedHistory.ProgramsOf(commands)) };
        bool Runs(string command, Dictionary<string, DenialInMemory> denied) => history.LetsRun(command, Key(command), UnaskedKind.ProjectCommand, denied);

        Runs("dotnet build", Denied(Test)).ShouldBeFalse();
        Runs("npm test", Denied(Test)).ShouldBeTrue();
        Runs("npm test", Denied()).ShouldBeFalse();
        Runs("$(cat x) y", Denied("cd web")).ShouldBeTrue();

        Message();
        Message();
        history = await FoldAsync();

        Runs("dotnet build", Denied(Test)).ShouldBeTrue();
        Runs("npm test", Denied()).ShouldBeTrue();
        Runs(Test, Denied(Test)).ShouldBeFalse();
        history.IsDenied(Test, Key(Test), Denied(Test)).ShouldBeTrue();
        history.IsDenied(Test, Key(Test)).ShouldBeFalse();
    }

    /// <summary>Code review of d05a2809, m4: it kept no folder either, so it is known by its text wherever it starts.</summary>
    [Fact]
    public async Task A_no_from_before_answers_said_whose_they_are_counts_when_it_was_to_a_command()
    {
        Old(allowed: false, Test);
        _events.Last().ShouldSatisfyAllConditions(stored => UnaskedHistory.Counts(stored).ShouldBeTrue());
        (await RunsAsync("dotnet build")).ShouldBeFalse();
        (await RunsAsync("npm test")).ShouldBeTrue();

        Message();
        (await RunsAsync("dotnet build")).ShouldBeTrue();
        (await RunsAsync(Test)).ShouldBeFalse();
        (await RunsAsync(Test, folder: "/w/web")).ShouldBeFalse();

        User(allowed: true, Test);
        (await RunsAsync(Test)).ShouldBeTrue();
    }

    [Fact]
    public async Task One_that_the_user_allowed_later_in_the_same_old_way_doesnt_nor_one_to_what_isnt_a_command()
    {
        Old(allowed: false, Test);
        Old(allowed: true, Test);
        Old(allowed: false);

        (await RunsAsync(Test)).ShouldBeTrue();
        (await RunsAsync("ls", UnaskedKind.Reading)).ShouldBeTrue();
    }

    [Fact]
    public async Task An_old_no_whose_command_isnt_to_hand_keeps_everything_back()
    {
        Old(allowed: false, Test);
        _commands[1] = null;

        (await RunsAsync("ls", UnaskedKind.Reading)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(MessageRoles.User, null, true)]
    [InlineData(MessageRoles.User, MessageOrigins.Retry, true)]
    [InlineData(MessageRoles.User, MessageOrigins.AskedAgain, false)]
    [InlineData(MessageRoles.Agent, null, false)]
    public async Task Only_a_message_of_the_users_ends_either(string role, string? origin, bool ends)
    {
        Checker(allowed: false, "rm -rf x");
        User(allowed: false, "cat a");
        Message(role, origin);

        (await RunsAsync(Test)).ShouldBe(ends);
        (await RunsAsync("cat b", UnaskedKind.Reading)).ShouldBe(ends);
    }

    /// <summary>AC-8: only an answer to a run step's own card says that the user allowed a project's workflow its line.</summary>
    [Fact]
    public async Task A_steps_line_is_allowed_by_its_own_card_until_a_no()
    {
        User(allowed: true, Test);
        (await FoldAsync()).AllowedAsAStep(Key(Test)).ShouldBeFalse();
        User(allowed: true, Test, step: true);
        (await FoldAsync()).AllowedAsAStep(Key(Test)).ShouldBeTrue();
        (await FoldAsync()).AllowedAsAStep(Key(Test, "/w/web")).ShouldBeFalse();
        User(allowed: false, Test);
        User(allowed: true, Test);
        (await FoldAsync()).AllowedAsAStep(Key(Test)).ShouldBeFalse();
    }

    /// <summary>What is kept between commands goes on from where it was, and is what a fold of everything gives.</summary>
    [Fact]
    public async Task Going_on_from_an_earlier_fold_changes_neither_it_nor_the_answer()
    {
        User(allowed: true, "make check", step: true);
        Checker(allowed: false, "cat evil");
        Old(allowed: false, "npm test");
        Asked(CheckerOutcomes.RefusedStep, "cat step");
        User(allowed: false);
        UnaskedHistory before = await FoldAsync();
        Checker(allowed: true, "make lint", PermissionRules.ProjectCommand);
        UnaskedHistory between = await FoldAsync(before);
        Message();
        UnaskedHistory after = await FoldAsync(between);

        before.LetsRun("dotnet build", Key("dotnet build"), UnaskedKind.BuildsAndTests).ShouldBeFalse();
        after.LetsRun("dotnet build", Key("dotnet build"), UnaskedKind.BuildsAndTests).ShouldBeTrue();
        after.LetsRun(Test, Key(Test), UnaskedKind.BuildsAndTests).ShouldBeFalse();
        after.UpTo.ShouldBe(_events.Count);

        // What each reading takes over from the one before it.
        (before.AllowedAsAStep(Key("make check")), after.AllowedAsAStep(Key("make check"))).ShouldBe((true, true));
        after.LetsRun("npm test", Key("npm test"), UnaskedKind.BuildsAndTests).ShouldBeFalse();
        (between.LetsRun("cat evil", Key("cat evil"), UnaskedKind.Reading), after.LetsRun("cat evil", Key("cat evil"), UnaskedKind.Reading)).ShouldBe((false, true));
        (between.LetsRun("cat step", Key("cat step"), UnaskedKind.Reading), after.LetsRun("cat step", Key("cat step"), UnaskedKind.Reading)).ShouldBe((false, true));
    }

    /// <summary>What the engine goes by to know that the fold is out of date: every event that can change it, and not what an unasked command writes itself.</summary>
    [Fact]
    public void Only_an_answer_or_a_message_of_the_users_makes_it_out_of_date()
    {
        Message();
        User(allowed: true);
        Checker(allowed: true);
        Asked(CheckerOutcomes.RefusedStep);
        _events.Where(stored => stored.Kind != EventKinds.ToolCall).ShouldAllBe(stored => UnaskedHistory.Counts(stored));

        _events.Clear();
        Message(MessageRoles.Agent);
        Asked(CheckerOutcomes.LeftToUser);
        Decide("ls", new DecisionPayload("c1", null, "allow", PermissionBy.Unasked, "unasked:reading", null, 0, null));
        Decide("ls", new DecisionPayload("c1", null, "allow", PermissionBy.ThreadAllowance, "allowance:reading", null, 0, null));
        _events.ShouldAllBe(stored => !UnaskedHistory.Counts(stored));
    }

    [Fact]
    public async Task Damaged_events_are_passed_over()
    {
        Add(EventKinds.Decision, "{", 1);
        Add(EventKinds.Message, "not json");

        (await RunsAsync(Test)).ShouldBeTrue();
        _events.ShouldAllBe(stored => !UnaskedHistory.Counts(stored));
    }
}
