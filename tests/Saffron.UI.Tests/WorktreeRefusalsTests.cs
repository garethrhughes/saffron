using Saffron.Contracts.Commits;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>A worktree Saffron won't make, remove or look into, in parts (feature 0047, round B; DQ-279, DQ-285), in the words that were built and in the frame's.</summary>
public sealed class WorktreeRefusalsTests : IDisposable
{
    private readonly Harness _harness = new(Fixtures.Create(Fixtures.NewThreadProject)!);

    public void Dispose() => _harness.Dispose();

    [Theory]
    [InlineData(SendBlock.WorktreeHooks)]
    [InlineData(SendBlock.WorktreeFilters)]
    [InlineData(SendBlock.WorktreeSettings)]
    [InlineData(SendBlock.WorktreeProgramLeftOut)]
    public void As_built_the_parts_are_the_built_sentence_and_no_word_is_lost(SendBlock block)
    {
        RefusalText refusal = WorktreeRefusals.ForStart(block, setting: null, _harness.Services.Providers.Words, framesWords: false).ShouldNotBeNull();

        (refusal.Line, refusal.DoText.Length > 0, refusal.DoText.EndsWith("Your text is kept.", StringComparison.Ordinal))
            .ShouldBe((RunSentences.ForBlock(block, _harness.Services.Providers.Words), true, true));
    }

    [Theory]
    [InlineData(SendBlock.WorktreeHooks, "No worktree was made: an agent could change a git hook of yours.")]
    [InlineData(SendBlock.WorktreeFilters, "No worktree was made: an agent could change a filter git runs.")]
    [InlineData(SendBlock.WorktreeSettings, "No worktree was made: an agent could change your git settings.")]
    [InlineData(SendBlock.WorktreeProgramLeftOut, "No worktree was made: git couldn't find a program it runs.")]
    public void In_the_frames_words_it_says_what_happened_then_what_to_do_and_that_the_text_is_kept(SendBlock block, string what)
    {
        RefusalText refusal = WorktreeRefusals.ForStart(block, "hook.lint.command", _harness.Services.Providers.Words, framesWords: true).ShouldNotBeNull();

        (refusal.What, refusal.Setting, refusal.DoText.EndsWith("Your text is kept.", StringComparison.Ordinal), refusal.Why.Length > 0).ShouldBe((what, "hook.lint.command", true, true));
    }

    [Theory]
    [InlineData(SendBlock.WorktreeFailed)]
    [InlineData(SendBlock.BaseBranchGone)]
    public void A_short_reason_stays_the_one_line_under_the_chips(SendBlock block) =>
        WorktreeRefusals.ForStart(block, setting: null, _harness.Services.Providers.Words).ShouldBeNull();

    [Fact]
    public async Task The_new_thread_form_names_the_setting_and_draws_the_parts_in_place_of_the_line()
    {
        _harness.World.Threads.StartBlock = SendBlock.WorktreeHooks;
        _harness.World.Threads.StartSetting = "hook.lint.command";
        ThreadSource source = new ProjectSource("saffron");
        using NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, source);
        _harness.Ui.Post(() => form.Apply(_harness.World.Workspace.NewThreadOf(source)));
        _harness.Ui.Post(() => form.SetProjects(_harness.World.Workspace.Snapshot.Projects));
        _harness.Ui.Post(() => form.Composer.Text = "Add a line to README.md");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.HasRefusal);

        _harness.Ui.Run(() => (form.Refusal!.Setting, form.ShowsStatusLine, form.Composer.Text)).ShouldBe(("hook.lint.command", false, "Add a line to README.md"));
    }

    [Fact]
    public void The_delete_question_names_the_hook_in_the_frames_words() =>
        string.Concat(WorktreeRefusals.Stays("hook.lint.command", framesWords: true).Select(run => run.Style == DialogRunStyle.Mono ? $"[{run.Text}]" : run.Text))
            .ShouldBe("Its worktree stays: an agent could change a git hook of yours that would run. To remove it too, cancel and change [hook.lint.command] first.");

    [Fact]
    public void Settings_in_the_project_say_first_what_happens_to_the_worktree() =>
        WorktreeRefusals.WithoutGit(framesWords: true).ShouldStartWith("Saffron deletes the worktree's folder without git, and its branch stays. Your git settings file,");

    [Theory]
    [InlineData(MergeWatchStatus.KeptHooksReachTree, "A git hook (hook.<name>.command) is set")]
    [InlineData(MergeWatchStatus.KeptFiltersReachTree, "A filter in your git configuration")]
    [InlineData(MergeWatchStatus.KeptSettingsInProject, "Your git settings file,")]
    public void A_worktree_kept_after_its_merge_holds_the_built_reason_behind_why(MergeWatchStatus status, string why)
    {
        RefusalText kept = WorktreeRefusals.KeptAfterMerge(status, framesWords: true).ShouldNotBeNull();

        (kept.What, kept.IsWarning, kept.Why.StartsWith(why, StringComparison.Ordinal)).ShouldBe(("Merged, but the worktree is kept", true, true));
        WorktreeRefusals.KeptAfterMerge(status, framesWords: false).ShouldBeNull();
    }

    [Fact]
    public void Another_reason_is_said_whole() => WorktreeRefusals.KeptAfterMerge(MergeWatchStatus.KeptBranchMoved, framesWords: true).ShouldBeNull();
}
