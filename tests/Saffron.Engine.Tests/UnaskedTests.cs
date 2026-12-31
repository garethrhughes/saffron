using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0056, AC-6 to AC-14 (ADR 0092): what runs without anyone being asked while the approving agent is on.</summary>
public sealed class UnaskedTests : IAsyncDisposable
{
    private const string Test = "dotnet test";
    private const string Listed = "sh check.sh";
    private const string File = "check: " + Listed + "\n";
    private const string Reading = PermissionBy.Unasked + " unasked:reading";
    private const string Building = PermissionBy.Unasked + " unasked:builds_and_tests";
    private const string Project = PermissionBy.Unasked + " unasked:project_command";

    private readonly CheckerWorld _world = new();
    private readonly InterceptingStoreHolder _store = new();

    public UnaskedTests()
    {
        _world.StandIn("dotnet", "npm", "sh", "rm");
        Fixture.WrapStore = inner => _store.Store = new InterceptingStore(inner);
    }

    private sealed class InterceptingStoreHolder
    {
        public InterceptingStore Store { get; set; } = null!;
    }

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private int Checks => Fixture.Provider.CheckRequests.Count;

    private Task<string> AcceptedAsync() => ProjectWithFileAsync(File, accepted: true, committed: true);

    private async Task<string> ProjectWithFileAsync(string file, bool accepted, bool committed)
    {
        string project = await _world.ProjectAsync(file);
        if (accepted)
        {
            await Fixture.AcceptCommandsFileAsync(project, file);
        }

        if (committed)
        {
            Fixture.Git.CommittedFiles[".saffron/commands.yml"] = file;
        }

        return project;
    }

    private async Task RunsUnaskedAsync(string command, string by)
    {
        int asked = Checks;
        (await _world.RunAsync(command).WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        (Checks, _world.Decisions()[^1]).ShouldBe((asked, by), command);
    }

    /// <summary>It goes to the approving agent, which allows it, and not to the user.</summary>
    private async Task IsLookedAtAsync(string command)
    {
        int asked = Checks;
        (await _world.RunAsync(command).WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        (Checks, _world.Decisions()[^1].Split(' ')[0]).ShouldBe((asked + 1, PermissionBy.Checker), command);
    }

    private async Task DenyAsync(string command)
    {
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync(command);
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        (await reply.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeFalse();
    }

    // AC-6 and AC-11

    [Theory]
    [InlineData("ls", Reading)]
    [InlineData("cat /dev/null | wc -l", Reading)]
    [InlineData(Test, Building)]
    [InlineData(Test + " | tail -3", Building)]
    public async Task Reading_and_known_builds_and_tests_run_with_no_call_and_no_card(string command, string by)
    {
        _world.Answers(CheckerWorld.Said("deny"));
        await _world.StartAsync(explained: true);

        await RunsUnaskedAsync(command, by);

        await _world.EndAsync();
        _world.Codes().ShouldBeEmpty();
        ToolCallItem row = _world.View.ToolCalls.ShouldHaveSingleItem();
        (row.Decision, row.Checker).ShouldBe((ToolCallDecision.RanUnasked, null));
        AnsweredRequest answer = (await _world.Threads.ReadAnswersAsync(_world.Thread, Token)).ShouldHaveSingleItem();
        (answer.By, answer.Allowed, answer.CameToYou).ShouldBe((AnswerGiver.Unasked, true, false));
        Fixture.Column("SELECT count(*) FROM thread_allowance").ShouldBe(["0"]);
        _world.View.Composer!.Allowances.ShouldBeEmpty();
        if (command.Length > 2)
        {
            _world.Log().ShouldNotContain(command);
        }


        await Fixture.RestartAsync();
        await using ThreadView after = Fixture.Observe(_world.Thread);
        await after.WaitForStateAsync(ThreadState.Done);
        after.ToolCalls.Single().Decision.ShouldBe(ToolCallDecision.RanUnasked);
    }

    [Fact]
    public async Task Anything_else_is_still_looked_at()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(explained: true);

        await IsLookedAtAsync("rm a");
        await IsLookedAtAsync("ls > out");
        await IsLookedAtAsync("dotnet run");
    }

    [Fact]
    public async Task With_the_switch_off_the_user_is_asked()
    {
        await _world.StartAsync(on: false);

        await _world.CardAsync("ls");

        Checks.ShouldBe(0);
    }

    /// <summary>While the chip says "Asks you", nothing extra runs.</summary>
    [Fact]
    public async Task With_a_model_the_yes_isnt_for_nothing_runs_unasked()
    {
        await _world.StartAsync(explained: true);
        await Fixture.Engine.Providers.SetCheckerModelAsync(new Contracts.Providers.ProviderId("fake"), "fake-large", warned: true, Token);

        await _world.CardAsync("ls");

        (Checks, _world.Codes().Single()).ShouldBe((0, "confirm_model"));
    }

    // AC-7

    [Fact]
    public async Task A_line_the_project_lists_runs_when_it_was_accepted_and_is_in_the_last_commit()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(explained: true, project: AcceptedAsync);

        await RunsUnaskedAsync(Listed, Project);

        // Byte for byte, and in its own folder.
        await IsLookedAtAsync(Listed + " ");
        Directory.CreateDirectory(Path.Combine(Fixture.Root, "projects", "plain", "web"));
        await RunsUnaskedAsync("cd web", Reading);
        await IsLookedAtAsync(Listed);
    }

    [Theory]
    [InlineData(false, true, "user_line_not_accepted")]
    [InlineData(true, false, "user_line_not_accepted")]
    public async Task One_that_wasnt_accepted_or_isnt_in_the_last_commit_goes_where_it_went(bool accepted, bool committed, string code)
    {
        await _world.StartAsync(project: () => ProjectWithFileAsync(File, accepted, committed), waits: accepted);
        if (!accepted)
        {
            // Saffron asks for a yes to them first.
            await _world.View.WaitForAsync(view => view.Gate is not null);
            await Fixture.Engine.Threads.AnswerGateAsync(_world.Thread, _world.View.Gate!.RequestSeq, new GateAnswer(GateAnswers.NotNow), Token);
        }

        await _world.TurnOnAsync(explained: true);

        await _world.CardAsync(Listed);

        (Checks, _world.Codes()[^1]).ShouldBe((0, code));
    }

    /// <summary>What Saffron found and the user's own line need no yes to the line, nor a commit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_detected_line_and_the_users_own_run(bool usersOwn)
    {
        TaskCompletionSource detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.CommandsDetected = () => detected.TrySetResult();
        await _world.StartAsync(explained: true, project: async () =>
        {
            Fixture.CommandDetector.Set(Path.Combine(Fixture.Root, "projects", "plain"), new ProjectCommandDetection([new ProjectCommandLine("check", usersOwn ? "sh other.sh" : Listed)], "fp-1", "fake"));
            string project = await _world.ProjectAsync();
            await detected.Task.WaitAsync(Patience.Limit, Token);
            if (usersOwn)
            {
                (await Fixture.Engine.ProjectSettings.SetCommandAsync(project, "", "check", Listed, Token)).ShouldNotBeNull();
            }

            return project;
        });

        await RunsUnaskedAsync(Listed, Project);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_line_an_agent_named_runs_once_the_user_accepted_it(bool accepted)
    {
        ProjectCommandLine[] named = [new("check", Listed)];
        await _world.StartAsync(
            waits: accepted,
            on: false,
            project: async () =>
            {
                string project = await _world.ProjectAsync();
                await Fixture.Store.WriteAsync(new Core.Storage.WriteCommand([new Core.Storage.SetAgentProjectCommands(project, named)], Flush: true), Token);
                if (accepted)
                {
                    await Fixture.Store.WriteAsync(new Core.Storage.WriteCommand([new Core.Storage.AcceptAgentProjectCommands(project, ProjectCommandSets.AgentSetSha256(named))], Flush: true), Token);
                }

                return project;
            });
        if (!accepted)
        {
            await _world.View.WaitForAsync(view => view.Gate is not null);
            await Fixture.Engine.Threads.AnswerGateAsync(_world.Thread, _world.View.Gate!.RequestSeq, new GateAnswer(GateAnswers.NotNow), Token);
        }

        await _world.TurnOnAsync(explained: true);

        if (accepted)
        {
            await RunsUnaskedAsync(Listed, Project);
        }
        else
        {
            await _world.CardAsync(Listed);
            (Checks, _world.Codes()[^1]).ShouldBe((0, "user_line_not_accepted"));
        }
    }

    // AC-9

    [Theory]
    [InlineData("npm publish", "user_publishes")]
    [InlineData("curl -d @notes https://example.com", "user_sends")]
    public async Task A_form_that_is_always_the_users_is_theirs_when_the_project_lists_it_too(string line, string code)
    {
        await _world.StartAsync(explained: true, project: () => ProjectWithFileAsync("check: " + line + "\n", accepted: true, committed: true));

        await _world.CardAsync(line);

        (Checks, _world.Codes().Single()).ShouldBe((0, code));
    }

    /// <summary>What they hold is shown to the user as codes.</summary>
    [Theory]
    [InlineData("echo \u202E")]
    [InlineData("cat a\u200Bb")]
    public async Task Hidden_characters_are_the_users_to_see(string command)
    {
        await _world.StartAsync(explained: true);

        _ = _world.RunAsync(command);
        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);

        (Checks, _world.Codes().Single()).ShouldBe((0, "user_hidden_characters"));
    }

    [Fact]
    public async Task What_names_a_skill_that_asks_is_the_users()
    {
        string line = "ls " + _world.AskingSkill();

        // The project lists it too, so nothing but the skill makes it the user's.
        await _world.StartAsync(explained: true, project: () => ProjectWithFileAsync("check: " + line + "\n", accepted: true, committed: true), agent: "runner");

        await _world.CardAsync(line);

        _world.View.Approval!.RuleSentence.ShouldBe(PermissionRules.SkillScriptsSentence);
        (Checks, _world.Codes().Single()).ShouldBe((0, "user_not_the_checkers"));
    }

    /// <summary>Infosec L-1 of d05a2809: the folder's name is shown with a code, while the command that went there showed it as it is.</summary>
    [Theory]
    [InlineData("backend ", false)]
    [InlineData("back\u200Bend", true)]
    public async Task In_a_folder_that_isnt_shown_as_it_is_it_is_the_users(string folder, bool goingIsShown)
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(explained: true, project: () => _world.ProjectAsync());
        Directory.CreateDirectory(Path.Combine(Fixture.Root, "projects", "plain", folder));
        Task<CommandReply> going = _world.RunAsync($"cd '{folder}'");
        if (goingIsShown)
        {
            await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
            await _world.AnswerAsync(_world.View.Approval!, ApprovalAnswer.AllowOnce);
        }

        (await going.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();

        await _world.CardAsync(Test);

        (Checks, _world.Codes()[^1]).ShouldBe((0, "user_start_folder_is_altered"));
    }

    [Fact]
    public async Task One_that_asks_for_the_network_doesnt_run_unasked()
    {
        await _world.StartAsync(explained: true, project: AcceptedAsync);

        await _world.CardAsync(Test, network: true);

        _world.Codes().ShouldBe(["user_network_form_not_listed"]);
    }

    [Fact]
    public async Task Nor_does_a_line_the_project_lists_that_asks_for_the_network()
    {
        await _world.StartAsync(explained: true, project: AcceptedAsync);

        await _world.CardAsync(Listed, network: true);

        _world.Codes().ShouldBe(["user_network_form_not_listed"]);
    }

    /// <summary>A thread is of the provider it was made with, and the model that answers is this one's.</summary>
    [Fact]
    public async Task In_a_thread_of_another_provider_nothing_runs_unasked()
    {
        await _world.StartAsync(explained: true);
        await _world.NextTurnAfterARestartAsync("Go on", () => Fixture.Execute("UPDATE thread SET provider_id = 'another'"));

        await _world.CardAsync("ls");

        (Checks, _world.Codes()).ShouldSatisfyAllConditions(seen => seen.Checks.ShouldBe(0), seen => seen.Item2.ShouldBe(["no_model"]));
    }

    // AC-10 and AC-10a

    [Fact]
    public async Task What_the_user_denied_is_theirs_and_what_starts_its_program_goes_to_the_model()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);
        await DenyAsync(Test);
        await _world.TurnOnAsync(explained: true);

        await IsLookedAtAsync(Test + " ");
        await IsLookedAtAsync("timeout 60 " + Test);
        await IsLookedAtAsync(Test + " --no-build");
        await IsLookedAtAsync(Test + " | tail -3");
        await RunsUnaskedAsync("npm test", Building);
        await RunsUnaskedAsync("ls", Reading);
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync(Test);
        card.Checker!.Why.ShouldBe(CheckerCardReason.YouRefused);

        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        (await reply.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        await RunsUnaskedAsync(Test, Building);
        await RunsUnaskedAsync(Test + " --no-build", Building);
    }

    [Fact]
    public async Task In_another_folder_it_is_looked_at()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);
        await DenyAsync(Test);
        await _world.TurnOnAsync(explained: true);
        (await _world.RunAsync("mkdir web")).Allowed.ShouldBeTrue();
        await RunsUnaskedAsync("cd web", Reading);

        await IsLookedAtAsync(Test);
    }

    [Fact]
    public async Task After_a_restart_and_a_message_the_very_command_is_still_theirs_and_its_program_isnt()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);
        await DenyAsync(Test);
        await _world.TurnOnAsync(explained: true);
        await IsLookedAtAsync(Test + " --no-build");

        await _world.NextTurnAfterARestartAsync("Go on");

        await RunsUnaskedAsync(Test + " --no-build", Building);
        (_, ApprovalCard card) = await _world.CardAsync(Test);
        card.Checker!.Why.ShouldBe(CheckerCardReason.YouRefused);
    }

    /// <summary>The same turn goes on, so there is no message: what the restart must not lose is the no, and the switch's words.</summary>
    [Fact]
    public async Task After_a_restart_alone_a_no_still_counts()
    {
        await _world.StartAsync(on: false);
        await DenyAsync(Test);
        await _world.TurnOnAsync(explained: true);
        await _world.EndAsync();
        await Fixture.RestartAsync();

        UnaskedHistory history = await _world.Threads.UnaskedHistoryAsync(_world.Thread, Token);

        history.LetsRun("dotnet build", CheckerHistory.KeyOf("dotnet build", "/"), UnaskedKind.BuildsAndTests).ShouldBeFalse();
        history.LetsRun("npm test", CheckerHistory.KeyOf("npm test", "/"), UnaskedKind.BuildsAndTests).ShouldBeTrue();
    }

    [Fact]
    public async Task After_a_no_to_what_cant_be_read_everything_is_looked_at()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);
        await DenyAsync("bash -c 'dotnet test'");
        await _world.TurnOnAsync(explained: true);

        await IsLookedAtAsync("ls");
        await IsLookedAtAsync("npm test");
    }

    /// <summary>Infosec L-5 of d05a2809: the user said it, whether the store could keep it or not.</summary>
    [Fact]
    public async Task A_no_that_couldnt_be_saved_is_still_theirs_until_they_allow_that_command()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync(Test);
        _store.Store.FailWrite = write => write.Ops.OfType<Core.Storage.AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision);
        await Should.ThrowAsync<Core.Storage.StoreWriteException>(() => _world.AnswerAsync(card, ApprovalAnswer.Deny));
        (await reply.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeFalse();
        await _world.TurnOnAsync(explained: true);

        // What starts its program goes to the model, and the rest runs.
        await IsLookedAtAsync("dotnet build");
        await RunsUnaskedAsync("npm test", Building);
        await RunsUnaskedAsync("ls", Reading);

        // A message ends the first and not the second, as for a no that was saved.
        await _world.NextTurnAsync("Go on");
        await RunsUnaskedAsync("dotnet build", Building);
        int asked = Checks;
        (reply, card) = await _world.CardAsync(Test);
        (card.Checker!.Why, Checks).ShouldBe((CheckerCardReason.YouRefused, asked));

        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        (await reply.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        await RunsUnaskedAsync(Test, Building);
    }

    /// <summary>Code review of e47f96a0: an allow takes back only a no from before it.</summary>
    [Fact]
    public async Task A_no_given_while_an_earlier_allow_is_being_saved_stands()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);
        (Task<CommandReply> first, ApprovalCard card) = await _world.CardAsync(Test);
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource save = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool IsAnswer(Core.Storage.WriteCommand write) => write.Ops.OfType<Core.Storage.AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision);
        _store.Store.HoldWrite = write =>
        {
            if (!IsAnswer(write))
            {
                return null;
            }

            saving.SetResult();
            return save.Task;
        };
        Task<AnswerResult> allowing = _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await saving.Task.WaitAsync(Patience.Limit, Token);
        _store.Store.HoldWrite = null;
        (Task<CommandReply> second, card) = await _world.CardAsync(Test);
        _store.Store.FailWrite = IsAnswer;
        await Should.ThrowAsync<Core.Storage.StoreWriteException>(() => _world.AnswerAsync(card, ApprovalAnswer.Deny));
        (await second.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeFalse();
        save.SetResult();
        await allowing.WaitAsync(Patience.Limit, Token);
        (await first.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        await _world.TurnOnAsync(explained: true);

        (_, card) = await _world.CardAsync(Test);

        (card.Checker!.Why, Checks).ShouldBe((CheckerCardReason.YouRefused, 0));
    }

    /// <summary>Infosec on e47f96a0: the very command is the user's, also where their no kept nothing but its call.</summary>
    [Fact]
    public async Task A_no_stored_before_answers_said_what_they_were_to_keeps_the_command_theirs_and_not_the_models()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);
        await DenyAsync(Test);
        await _world.TurnOnAsync(explained: true);
        await _world.NextTurnAfterARestartAsync("Go on", () => Fixture.Execute("UPDATE event SET payload_json = json_remove(payload_json, '$.command', '$.command_key') WHERE kind = 'decision'"));

        (_, ApprovalCard card) = await _world.CardAsync(Test);

        (card.Checker!.Why, Checks).ShouldBe((CheckerCardReason.YouRefused, 0));
    }

    /// <summary>An allowance the user gave on a card is unchanged: it is theirs, and comes first.</summary>
    [Fact]
    public async Task What_the_user_allowed_for_the_thread_still_runs_by_that()
    {
        await _world.StartAsync(on: false);
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("cat /dev/null");
        await _world.AnswerAsync(card, ApprovalAnswer.AllowForThread);
        await reply;
        await _world.TurnOnAsync(explained: true);

        await RunsUnaskedAsync("ls", "thread_allowance allowance:reading");
        await RunsUnaskedAsync(Test, Building);
    }

    // AC-10b

    [Fact]
    public async Task After_the_model_refused_a_command_builds_and_tests_are_looked_at_until_it_allows_one()
    {
        _world.Answers(CheckerWorld.Said("deny", "No."));
        await _world.StartAsync(explained: true, project: AcceptedAsync);
        (await _world.RunAsync("rm a")).Allowed.ShouldBeFalse();
        await RunsUnaskedAsync("ls", Reading);

        _world.Answers(CheckerWorld.Said("allow"));
        await IsLookedAtAsync("rm b");
        await IsLookedAtAsync(Listed);

        await RunsUnaskedAsync(Test, Building);
        await RunsUnaskedAsync(Listed, Project);
        _world.Codes().ShouldBeEmpty();
    }

    /// <summary>Code review of d05a2809, M1: another build allowed says nothing of the one that was refused, which goes where it went before: to the user.</summary>
    [Fact]
    public async Task What_the_model_refused_doesnt_run_once_it_allows_another_build()
    {
        const string evil = Test + " evil";
        _world.Answers(CheckerWorld.Said("deny", "No."));
        await _world.StartAsync(explained: true);
        (await _world.RunAsync("rm a")).Allowed.ShouldBeFalse();
        (await _world.RunAsync(evil)).Allowed.ShouldBeFalse();
        _world.Answers(CheckerWorld.Said("allow"));
        await IsLookedAtAsync("dotnet build");
        await RunsUnaskedAsync(Test, Building);

        (_, ApprovalCard card) = await _world.CardAsync(evil);

        card.Checker!.Why.ShouldBe(CheckerCardReason.RefusedBefore);
    }

    /// <summary>Code review of d05a2809, m4.</summary>
    [Theory]
    [InlineData("runs", false)]
    [InlineData("changes", true)]
    public async Task A_no_stored_before_answers_said_what_they_were_to_counts_when_its_call_was_a_command(string effect, bool runs)
    {
        await _world.StartAsync(on: false);
        await DenyAsync(Test);
        await _world.EndAsync();
        await Fixture.Store.FlushAsync(Token);
        Fixture.Execute("UPDATE event SET payload_json = json_remove(payload_json, '$.command', '$.command_key') WHERE kind = 'decision'");
        Fixture.Execute($"UPDATE event SET payload_json = json_set(payload_json, '$.effect', '{effect}') WHERE kind = 'tool_call'");
        await Fixture.RestartAsync();

        UnaskedHistory history = await _world.Threads.UnaskedHistoryAsync(_world.Thread, Token);

        history.LetsRun("dotnet build", CheckerHistory.KeyOf("dotnet build", "/"), UnaskedKind.BuildsAndTests).ShouldBe(runs);
    }

    // AC-12

    /// <summary>Code review of d05a2809, M3: what the approving agent was asked about is its to answer, whatever the user allows meanwhile.</summary>
    [Fact]
    public async Task What_the_model_was_asked_about_doesnt_run_unasked_when_it_refuses_it()
    {
        _world.Answers(CheckerWorld.Said("deny", "No."));
        await _world.StartAsync(on: false);
        await DenyAsync(Test);
        await _world.TurnOnAsync(explained: true);
        (Task<CommandReply> first, ApprovalCard card) = await _world.CardAsync(Test);
        Fixture.Signals.BeforeCheck = async () =>
        {
            Fixture.Signals.BeforeCheck = null;
            await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
            (await first.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        };

        CommandReply reply = await _world.RunAsync(Test + " --no-build").WaitAsync(Patience.Limit, Token);

        (reply.Allowed, _world.Decisions()[^1].Split(' ')[0]).ShouldBe((false, PermissionBy.Checker));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_switch_turned_off_or_a_no_just_before_it_runs_wins(bool no)
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);
        (Task<CommandReply> first, ApprovalCard card) = await _world.CardAsync("ls | sort > out");
        await _world.TurnOnAsync(explained: true);
        int times = 0;
        Fixture.Signals.BeforeUnasked = async () =>
        {
            if (++times == 1)
            {
                await (no ? (Task)_world.AnswerAsync(card, ApprovalAnswer.Deny) : _world.Threads.SetCheckerAsync(_world.Thread, choice: null, Token));
            }
        };

        if (no)
        {
            // What was denied can't be read, so nothing runs unasked: it goes to the model, not to the user.
            await IsLookedAtAsync("ls");
            (await first.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeFalse();
        }
        else
        {
            Task<CommandReply> second = _world.RunAsync("ls");
            await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
            await _world.View.WaitWhileAtWorkAsync(view => view.Approval?.Input == "ls");
            (Checks, second.IsCompleted).ShouldBe((0, false));
        }

        times.ShouldBe(1);
    }

    // AC-13

    [Fact]
    public async Task Cards_that_wait_are_settled_as_the_user_turns_it_on_and_the_others_stay()
    {
        await _world.StartAsync(on: false);
        Task<CommandReply> reading = _world.RunAsync("ls");
        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        Task<CommandReply> removing = _world.RunAsync("rm a");
        Task<CommandReply> testing = _world.RunAsync(Test);
        await _world.View.WaitWhileAtWorkAsync(view => view.Approval?.MoreWaiting == 2);
        ApprovalCard first = _world.View.Approval!;

        await _world.TurnOnAsync(explained: true);

        ((await reading.WaitAsync(Patience.Limit, Token)).Allowed, (await testing.WaitAsync(Patience.Limit, Token)).Allowed, removing.IsCompleted, Checks).ShouldBe((true, true, false, 0));
        _world.Decisions().Order(StringComparer.Ordinal).ShouldBe([Building, Reading]);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'decision' AND json_extract(payload_json, '$.request_seq') IS NOT NULL").ShouldBe(["2"]);
        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is { Input: "rm a", MoreWaiting: 0 });

        // A Deny that comes too late: it ran, and the row says so.
        (await _world.AnswerAsync(first, ApprovalAnswer.Deny)).ShouldBe(AnswerResult.NotPending);
        ToolCallItem row = _world.View.ToolCalls.Single(call => call.Target == "ls");
        row.Decision.ShouldBe(ToolCallDecision.RanUnasked);
        (await _world.Threads.ReadAnswersAsync(_world.Thread, Token)).ShouldAllBe(answer => answer.By == AnswerGiver.Unasked && answer.Allowed);
    }

    [Fact]
    public async Task A_card_for_what_the_user_denied_before_stays()
    {
        await _world.StartAsync(on: false);
        await DenyAsync("ls");
        await _world.CardAsync("ls");

        await _world.TurnOnAsync(explained: true);

        _world.Decisions().ShouldBe(["user "]);
        _world.View.Approval.ShouldNotBeNull().Input.ShouldBe("ls");
    }

    /// <summary>What the model left to the user, or refused, stays theirs when they turn the switch on once more.</summary>
    [Fact]
    public async Task A_card_the_model_left_to_the_user_stays()
    {
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync();
        (Task<CommandReply> reply, _) = await _world.CardAsync("ls");

        await _world.TurnOnAsync(explained: true);

        // The switch was turned on, and what waited settled, before a later command is decided.
        await RunsUnaskedAsync("pwd", Reading);
        _world.Decisions().ShouldBe([Reading]);
        (_world.View.Approval?.Input, reply.IsCompleted, _world.Codes().Single()).ShouldBe(("ls", false, "left_to_user"));
        await RunsUnaskedAsync("ls", Reading);
    }

    [Fact]
    public async Task So_does_one_for_what_the_model_refused_before()
    {
        _world.Answers(CheckerWorld.Said("deny", "No."));
        await _world.StartAsync();
        (await _world.RunAsync("ls")).Allowed.ShouldBeFalse();
        (Task<CommandReply> reply, _) = await _world.CardAsync("ls");

        await _world.TurnOnAsync(explained: true);

        await RunsUnaskedAsync("pwd", Reading);
        _world.Decisions().Select(decision => decision.Split(' ')[0]).ShouldBe([PermissionBy.Checker, PermissionBy.Unasked]);
        (reply.IsCompleted, _world.Codes().Single()).ShouldBe((false, "refused_before"));
    }

    [Fact]
    public async Task No_card_is_settled_because_a_model_can_be_used_again_by_itself()
    {
        await _world.StartAsync(explained: true);
        Contracts.Providers.ProviderId provider = new("fake");
        await Fixture.Engine.Providers.SetCheckerModelAsync(provider, "fake-large", warned: true, Token);
        (Task<CommandReply> reply, _) = await _world.CardAsync("ls");

        await Fixture.Engine.Providers.SetCheckerModelAsync(provider, "fake-default", warned: false, Token);

        await RunsUnaskedAsync("ls", Reading);
        reply.IsCompleted.ShouldBeFalse();

        // Their own yes does.
        await _world.TurnOnAsync(explained: true);
        (await reply.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
    }

    /// <summary>Turned on while the store has the request in hand: nobody else would settle it.</summary>
    [Fact]
    public async Task A_card_whose_request_was_being_saved_as_it_was_turned_on_is_settled_too()
    {
        await _world.StartAsync(on: false);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.Store.HoldWritten = write =>
        {
            if (!write.Ops.OfType<Core.Storage.AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request))
            {
                return null;
            }

            asked.TrySetResult();
            return held.Task;
        };
        Task<CommandReply> reply = _world.RunAsync("ls");
        await asked.Task.WaitAsync(Patience.Limit, Token);

        await _world.TurnOnAsync(explained: true);
        reply.IsCompleted.ShouldBeFalse();
        held.SetResult();

        (await reply.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        _world.Decisions().ShouldBe([Reading]);
    }

    // AC-14

    [Fact]
    public async Task In_a_thread_turned_on_before_the_words_said_so_the_model_looks_at_everything_until_it_is_turned_on_again()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();
        await IsLookedAtAsync("ls");
        await _world.View.WaitForAsync(view => view.Composer?.Checker is { IsOn: true, LooksAtEverything: true });

        await _world.TurnOnAsync(explained: true);

        await RunsUnaskedAsync("ls", Reading);
        await _world.View.WaitForAsync(view => view.Composer?.Checker is { IsOn: true, LooksAtEverything: false });
        Fixture.Column("SELECT coalesce(json_extract(payload_json, '$.explanation'), 'absent') FROM event WHERE kind = 'checker_switched' ORDER BY seq").ShouldBe(["absent", "1"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Which_words_it_was_turned_on_under_is_known_after_a_restart(bool explained)
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(explained: explained);

        await _world.NextTurnAfterARestartAsync("Go on");

        await (explained ? RunsUnaskedAsync("ls", Reading) : IsLookedAtAsync("ls"));
    }

    /// <summary>A form that says it told more than any words say is taken for the words there are.</summary>
    [Fact]
    public async Task A_new_thread_starts_with_the_words_of_its_form()
    {
        await _world.StartAsync(checker: CheckerWorld.Explained with { Explanation = 99 }, on: false);

        await RunsUnaskedAsync("ls", Reading);

        _world.Threads.CheckerIn(_world.Thread)!.Explanation.ShouldBe(CheckerExplanations.Current);
    }
}
