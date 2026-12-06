using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0009, section 7: "Import agents from a folder…" in the agent list, its preview dialog and the answers (placeholders, DQ-87).</summary>
public sealed class ImportAgentsTests
{
    private static readonly ImportPreview Preview = new(
        "p1", "saffron", ImportTarget.Project, "app", ["developer", "reviewer"], ["engineering-rules"],
        [
            new ImportNotice(ImportNoticeKind.Orchestrator, "create-feature"),
            new ImportNotice(ImportNoticeKind.Orchestrator, "jira-feature"),
            new ImportNotice(ImportNoticeKind.Problem, "broken", "agents/broken.md, line 1: The file does not start with front matter (a line of ---)."),
            new ImportNotice(ImportNoticeKind.ToolsLeftOut, "reviewer", "WebFetch"),
            new ImportNotice(ImportNoticeKind.ToolsLeftOut, "infosec", "WebFetch"),
            new ImportNotice(ImportNoticeKind.SummaryOnly, "release"),
            new ImportNotice(ImportNoticeKind.KeptChanged, "design"),
            new ImportNotice(ImportNoticeKind.LinksNotBrought, "architect", "1"),
            new ImportNotice(ImportNoticeKind.LinksNotBrought, "design", "2"),
        ],
        ConflictLines: 11);

    private static string Text(IEnumerable<DialogRun> runs) => string.Concat(runs.Select(run => run.Text));

    [Fact]
    public void The_preview_names_where_it_goes_what_it_brings_and_each_kind_of_notice()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview);

        dialog.Title.ShouldBe("Import agents");
        dialog.Width.ShouldBe(DialogWidth.Wide);
        Text(dialog.Body).ShouldBe($"From saffron into {AppIdentity.ProjectFolderName}/ in app: 2 agents and 1 skill. The folder is left as it is; later changes to it don't follow.");
        dialog.Body.Where(run => run.Style == DialogRunStyle.Mono).Select(run => run.Text).ShouldBe(["saffron", AppIdentity.ProjectFolderName + "/"]);
        dialog.Warnings.Select(Text).ShouldBe(
        [
            "Not imported: broken. agents/broken.md, line 1: The file does not start with front matter (a line of ---).",
            "Not imported: create-feature, jira-feature. They drive other agents; workflows will do that.",
            "Kept as they are, changed since they were imported: design.",
            "WebFetch is left out of reviewer, infosec: Saffron does not offer it.",
            "Return only a summary, as Saffron has no fields for their role: release.",
            "3 links to files not brought in, kept as written, in architect, design.",
            "11 lines tell the agent to branch, commit, push or open a pull request, which Saffron does itself. Import and rewrite adds a note at the top of each file that has one.",
        ]);
        dialog.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe(
            [("Cancel", DialogButtonKind.Ghost), ("Import as written", DialogButtonKind.Ghost), ("Import and rewrite", DialogButtonKind.Raised)]);
        (dialog.FocusedButton, dialog.CancelButton).ShouldBe((0, 0));
    }

    [Fact]
    public void The_answers_are_cancel_as_written_and_rewrite_and_with_no_conflict_one_import()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview);
        ImportSentences.Answer(dialog, 0).ShouldBeNull();
        ImportSentences.Answer(dialog, 1).ShouldBe(false);
        ImportSentences.Answer(dialog, 2).ShouldBe(true);

        DialogRequest plain = ImportSentences.PreviewDialog(Preview with { ConflictLines = 0, Into = ImportTarget.EveryProject, ProjectName = null });
        plain.Buttons.Select(button => button.Text).ShouldBe(["Cancel", "Import"]);
        ImportSentences.Answer(plain, 1).ShouldBe(false);
        Text(plain.Body).ShouldContain($"into ~/{AppIdentity.GlobalFolderName}/, for every project:");
    }

    [Fact]
    public void A_preview_with_nothing_to_write_only_closes()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with { Agents = [], Skills = [] });

        dialog.Title.ShouldBe("Nothing to import");
        dialog.Buttons.ShouldHaveSingleItem().Text.ShouldBe("Close");
        ImportSentences.Answer(dialog, 0).ShouldBeNull();
    }

    [Theory]
    [InlineData(ImportRefusal.NothingToImport, "This folder has no agents or skills to import.")]
    [InlineData(ImportRefusal.SourceChanged, "Nothing was imported; try again.")]
    [InlineData(ImportRefusal.PreviewExpired, "more than ten minutes old")]
    [InlineData(ImportRefusal.TargetUnwritable, "is a link or cannot be written")]
    public void Each_refusal_says_why(ImportRefusal reason, string words)
    {
        ImportSentences.Reason(reason, null, ImportTarget.Project).ShouldContain(words);
    }

    [Fact]
    public async Task The_agent_list_ends_with_the_import_item_which_previews_and_imports_as_answered()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        workspace.Apply(new([new Saffron.Contracts.Workspace.WorkspaceReset(harness.World.Workspace.Snapshot)]));
        await workspace.NewScratchpadThreadAsync();
        await harness.Ui.Until(() => workspace.Current is NewThreadViewModel);
        NewThreadViewModel form = (NewThreadViewModel)workspace.Current!;

        await form.ToggleAgentMenuCommand.ExecuteAsync(null);
        await harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);
        PopoverItem last = form.Menu.Shown[^1];
        last.Label.ShouldBe(ImportSentences.Choice);
        last.IsPinned.ShouldBeTrue();

        harness.Folders.Answer = "/home/someone/code/saffron";
        harness.World.Threads.ImportPreview = Preview;
        last.Command!.Execute(null);
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        form.OpenMenu.ShouldBe(ChipMenu.None);
        harness.World.Threads.ImportPreviews.ShouldBe([(new ScratchpadSource(), "/home/someone/code/saffron")]);

        harness.Dialogs.Choose(2);
        await harness.Ui.Until(() => harness.World.Threads.Imports.Count == 1 && form.OpenMenu == ChipMenu.Agent);
        harness.World.Threads.Imports.ShouldBe([("p1", true)]);
    }

    [Fact]
    public async Task Cancel_imports_nothing_and_a_failure_is_said_in_a_dialog()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        workspace.Apply(new([new Saffron.Contracts.Workspace.WorkspaceReset(harness.World.Workspace.Snapshot)]));
        await workspace.NewScratchpadThreadAsync();
        await harness.Ui.Until(() => workspace.Current is NewThreadViewModel);
        NewThreadViewModel form = (NewThreadViewModel)workspace.Current!;
        harness.Folders.Answer = "/home/someone/code/saffron";
        harness.World.Threads.ImportPreview = Preview;

        Task cancelled = workspace.ImportAgentsAsync(form, new ScratchpadSource());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Dialogs.Choose(0);
        await cancelled;
        harness.World.Threads.Imports.ShouldBeEmpty();

        harness.World.Threads.ImportResult = new ImportFailed(ImportRefusal.SourceChanged);
        Task failed = workspace.ImportAgentsAsync(form, new ScratchpadSource());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Dialogs.Choose(1);
        await harness.Ui.Until(() => harness.Dialogs.Current?.Buttons.Count == 1);
        Text(harness.Dialogs.Current!.Body).ShouldContain("changed after the preview");
        harness.Dialogs.Choose(0);
        await failed;
    }
}
