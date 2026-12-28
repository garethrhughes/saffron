using Saffron.Contracts.Commits;
using Saffron.Contracts.Workspace;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0047, round D, infosec N-1: Settings, Projects on a project whose folder doesn't answer, on a clock the test moves.</summary>
public sealed class ProjectFolderNeverAnswersTests : IAsyncDisposable
{
    private readonly ManualTimeProvider _time = new();
    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;

    public ProjectFolderNeverAnswersTests() => _fixture = new EngineFixture(_time) { WrapStore = inner => _store = new InterceptingStore(inner) };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Project => Path.Combine(_fixture.Root, "projects", "far");

    private IProjectSettings Settings => _fixture.Engine.ProjectSettings;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    /// <summary>A network folder that is gone: the look at it never returns, and heeds nothing. The change is made, the page says what it couldn't read, and the next request goes on.</summary>
    [Fact]
    public async Task A_folder_that_never_answers_is_given_up_after_the_limit_and_a_withdrawal_is_made()
    {
        Directory.CreateDirectory(Project);
        TaskCompletionSource detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.CommandsDetected = () => detected.TrySetResult();
        await _fixture.StartAsync();
        string project = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        await detected.Task.WaitAsync(Token);
        await _fixture.Store.WriteAsync(
            new WriteCommand([new AcceptProjectCommandsFile(project, "file-hash"), new SetUserProjectCommand(project, "build", "mine")], Flush: true), Token);
        using ManualResetEventSlim answers = new();
        using SemaphoreSlim looked = new(0);
        _fixture.Files.Looking = path =>
        {
            if (path == Project)
            {
                looked.Release();
                answers.Wait(CancellationToken.None);
            }
        };

        try
        {
            Task<ProjectSettings?> withdrawing = Settings.WithdrawAcceptanceAsync(project, Token);
            await looked.WaitAsync(Token);
            _time.Advance(IProjectSettings.FolderLimit - TimeSpan.FromMilliseconds(1));
            withdrawing.IsCompleted.ShouldBeFalse();
            _time.Advance(TimeSpan.FromMilliseconds(1));
            ProjectSettings withdrawn = (await withdrawing)!;

            (withdrawn.HasAcceptance, withdrawn.FileProblem, withdrawn.Problem).ShouldBe((false, "Couldn't read this project's settings.", null));
            withdrawn.Commands.ShouldContain(command => command.Name == "build" && command.Line == "mine");
            (await _fixture.Store.ReadProjectCommandsAsync(project, Token)).State.AcceptedFileSha256.ShouldBeNull();

            Task<ProjectSettings?> detecting = Settings.DetectAgainAsync(project, Token);
            for (int look = 0; look < 2; look++)
            {
                await looked.WaitAsync(Token);
                _time.Advance(IProjectSettings.FolderLimit);
            }

            (await detecting)!.Problem.ShouldBe(ProjectSettingsService.CouldNotDetect);
        }
        finally
        {
            _fixture.Files.Looking = null;
            answers.Set();
        }
    }

    /// <summary>The change of a rule is stored at once, and one project's folder never holds up another project's rule.</summary>
    [Fact]
    public async Task One_projects_folder_that_never_answers_leaves_every_rule_readable_and_changeable()
    {
        (string far, string near) = await StartWithSuggestionAsync();
        ReviewRequirement[] mine = [new("mine", "ok == true")];
        using HeldLooks held = new(_fixture, "review.yml", far: Project);

        Task<ReviewRuleView> reading = Rules.ReadAsync(far, Token);
        await held.Looked.WaitAsync(Token);
        (await Rules.ReadAsync(near, Token)).IsDefault.ShouldBeTrue();
        (await Rules.SetAsync(near, mine, Token)).Reviewers.ShouldBe(mine);

        Task<ReviewRuleView> saving = Rules.SetAsync(far, mine, Token);
        await held.Looked.WaitAsync(Token);
        (await _fixture.Store.ReadSettingAsync("review.rule." + far, Token)).ShouldNotBeNull();
        _time.Advance(IProjectSettings.FolderLimit);

        ReviewRuleView saved = await saving;
        (saved.Reviewers.Single(), saved.Problem).ShouldBe((mine[0], null));
        (await reading).Reviewers.ShouldBe(mine);
    }

    /// <summary>A suggestion that couldn't be read is said, can't be accepted, and stays said: it is never "none", and refusing it answers no file.</summary>
    [Fact]
    public async Task A_suggestion_whose_folder_never_answers_is_a_problem_and_never_none()
    {
        (string far, _) = await StartWithSuggestionAsync();
        RuleSuggestion real = (await Rules.ReadAsync(far, Token)).Suggestion!;
        await Rules.RefuseSuggestionAsync(far, real.Id, Token);
        string? answered = await _fixture.Store.ReadSettingAsync("review.rule." + far, Token);
        using (HeldLooks held = new(_fixture, "review.yml", far: Project))
        {
            RuleSuggestion unread = (await GivenUpAsync(held, Rules.ReadAsync(far, Token))).Suggestion!;
            (unread.Adds.Count, unread.Problem).ShouldBe((0, ".saffron/review.yml can't be used: The project's folder didn't answer."));

            ReviewRuleView refused = await GivenUpAsync(held, Rules.RefuseSuggestionAsync(far, unread.Id, Token));
            (refused.Suggestion!.Id, refused.Suggestion.Problem).ShouldBe((unread.Id, unread.Problem));
            (await _fixture.Store.ReadSettingAsync("review.rule." + far, Token)).ShouldBe(answered);

            ReviewRuleView accepted = await GivenUpAsync(held, Rules.AcceptSuggestionAsync(far, real.Id, Token));
            (accepted.IsDefault, accepted.Problem).ShouldBe((true, unread.Problem));
        }

        (await Rules.ReadAsync(far, Token)).Suggestion.ShouldBeNull();
    }

    /// <summary>The limit is on the look alone: what was found is written however long the store takes, and the page never says otherwise.</summary>
    [Fact]
    public async Task What_detect_again_found_is_stored_however_long_the_write_takes()
    {
        (string far, _) = await StartWithSuggestionAsync();
        _fixture.CommandDetector.Set(Project, "fp-2", ("build", "make again"));
        TaskCompletionSource writing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<ReplaceDetectedProjectCommands>().Any())
            {
                return null;
            }

            writing.TrySetResult();
            return written.Task;
        };

        Task<ProjectSettings?> detecting = Settings.DetectAgainAsync(far, Token);
        await writing.Task.WaitAsync(Token);
        _time.Advance(IProjectSettings.FolderLimit);
        written.SetResult();

        ProjectSettings settings = (await detecting)!;
        settings.Problem.ShouldBeNull();
        settings.Commands.ShouldContain(command => command.Name == "build" && command.Line == "make again");
    }

    private IReviewRules Rules => _fixture.Engine.ReviewRules;

    private async Task<ReviewRuleView> GivenUpAsync(HeldLooks held, Task<ReviewRuleView> asked)
    {
        await held.Looked.WaitAsync(Token);
        _time.Advance(IProjectSettings.FolderLimit);
        return await asked;
    }

    /// <summary>Two projects, the first with a suggestion in its folder.</summary>
    private async Task<(string Far, string Near)> StartWithSuggestionAsync()
    {
        string near = Path.Combine(_fixture.Root, "projects", "near");
        Directory.CreateDirectory(near);
        Directory.CreateDirectory(Path.Combine(Project, ".saffron"));
        await File.WriteAllTextAsync(Path.Combine(Project, ".saffron", "review.yml"), "reviewers:\n  - agent: infosec\n    condition: ok == true\n", Token);
        using SemaphoreSlim detected = new(0);
        _fixture.Signals.CommandsDetected = () => detected.Release();
        await _fixture.StartAsync();
        string first = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        string second = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(near, Token)).ProjectId;
        await detected.WaitAsync(Token);
        await detected.WaitAsync(Token);
        _fixture.Signals.CommandsDetected = null;
        return (first, second);
    }

    /// <summary>While it lives, a look at a file of that name below the folder doesn't return.</summary>
    private sealed class HeldLooks : IDisposable
    {
        private readonly EngineFixture _fixture;
        private readonly ManualResetEventSlim _answers = new();

        public HeldLooks(EngineFixture fixture, string name, string far)
        {
            _fixture = fixture;
            fixture.Files.Looking = path =>
            {
                if (path.StartsWith(far, StringComparison.Ordinal) && Path.GetFileName(path) == name)
                {
                    Looked.Release();
                    _answers.Wait(CancellationToken.None);
                }
            };
        }

        public SemaphoreSlim Looked { get; } = new(0);

        // Neither is disposed: a look that was given up may still be leaving them.
        public void Dispose()
        {
            _fixture.Files.Looking = null;
            _answers.Set();
        }
    }
}
