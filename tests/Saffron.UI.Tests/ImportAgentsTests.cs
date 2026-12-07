using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0009, section 7, as the designer drew it (AgentsSheet, DQ-87): the import item, the 600 px preview dialog and its answers.</summary>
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
            new ImportNotice(ImportNoticeKind.ConflictingLines, "engineering-rules", "4"),
            new ImportNotice(ImportNoticeKind.ConflictingLines, "developer", "7"),
        ],
        ConflictLines: 11,
        SharedSkill: "engineering-rules");

    private static string Text(IEnumerable<DialogRun> runs) => string.Concat(runs.Select(run => run.Text));

    [Fact]
    public void The_preview_is_600_wide_and_its_sentence_names_the_folder_and_where_it_goes_in_Geist_Mono()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview);

        dialog.Title.ShouldBe("Import agents");
        dialog.Width.ShouldBe(DialogWidth.Import);
        Text(dialog.Body).ShouldBe($"From saffron into {AppIdentity.ProjectFolderName}/ in this project: 2 agents and the skill engineering-rules.");
        dialog.Body.Where(run => run.Style == DialogRunStyle.Literal).Select(run => run.Text).ShouldBe(["saffron", AppIdentity.ProjectFolderName + "/", "engineering-rules"]);
    }

    [Fact]
    public void The_home_folder_is_named_as_the_frame_does()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with { Into = ImportTarget.EveryProject, ProjectName = null, Skills = [], SharedSkill = null });

        Text(dialog.Body).ShouldBe($"From saffron into ~/{AppIdentity.GlobalFolderName}/ in your home folder: 2 agents.");
    }

    [Fact]
    public void Each_kind_of_finding_is_a_row_with_its_count_in_the_order_of_DQ_107_and_the_flagged_lines_last_in_warn()
    {
        // DQ-107: what is imported; what changes on the way in; what is left alone; the flagged lines last, the only warn row.
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview);

        dialog.Warnings.ShouldBeEmpty();
        dialog.FindingRows.Select(row => (row.Mark, row.Count, row.Text)).ShouldBe(
        [
            (DialogFindingMark.Ok, 2, "agents to import"),
            (DialogFindingMark.Ok, 1, "skill made from the shared files (RULES.md, rules/, templates/)"),
            (DialogFindingMark.Info, 1, "tool or model left out (not on Saffron's list, or not offered by the provider)"),
            (DialogFindingMark.Info, 3, "links to files outside the folder not brought in"),
            (DialogFindingMark.Info, 1, "agent returns only a summary: its role isn't one Saffron knows"),
            (DialogFindingMark.Info, 1, "file kept as it is: changed since an earlier import"),
            (DialogFindingMark.Left, 2, "not imported: they drive other agents, which workflows do here"),
            (DialogFindingMark.Left, 1, "file Saffron can't read: not text, or not UTF-8"),
            (DialogFindingMark.Warn, 11, "lines tell agents to branch, commit, push or open pull requests"),
        ]);
        dialog.FindingRows.Select(row => row.IsOpen).ShouldBe([true, false, false, false, false, false, false, false, false]);
    }

    [Fact]
    public void Cut_descriptions_are_an_info_row_naming_the_limit_the_engine_cut_to_before_the_tools_left_out()
    {
        // The number is the engine's limit, carried on the notice, never a literal here (the limit can change).
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with
        {
            Notices = [.. Preview.Notices, new ImportNotice(ImportNoticeKind.DescriptionShortened, "architect", "1024"), new ImportNotice(ImportNoticeKind.DescriptionShortened, "infosec", "1024")],
        });

        DialogFinding row = dialog.FindingRows[2];
        (row.Mark, row.Count, row.Text).ShouldBe((DialogFindingMark.Info, 2, "descriptions cut to 1,024 characters"));
        row.Names.ShouldBe(["architect", "infosec"]);
    }

    [Fact]
    public void Each_row_opens_to_its_names()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview);

        dialog.FindingRows.Select(row => string.Join(", ", row.Names)).ShouldBe(
        [
            "developer, reviewer",
            "engineering-rules",
            "WebFetch (reviewer, infosec)",
            "architect, design",
            "release",
            "design",
            "create-feature, jira-feature",
            "broken (agents/broken.md, line 1: The file does not start with front matter (a line of ---).)",
            "engineering-rules (4), developer (7)",
        ]);
    }

    [Fact]
    public void A_skills_git_folder_left_out_is_a_left_row_naming_the_skill_infosec_3e_M2()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(new ImportPreview(
            "p2", "caveman-main", ImportTarget.Project, "app", [], ["caveman"], [new ImportNotice(ImportNoticeKind.GitFolderLeftOut, "caveman")], 0));

        DialogFinding row = dialog.FindingRows[^1];
        (row.Mark, row.Count, row.Text).ShouldBe((DialogFindingMark.Left, 1, "left out: its git folder"));
        row.Names.ShouldBe(["caveman"]);
    }

    [Fact]
    public void A_skill_folder_previews_as_Import_a_skill_naming_the_skill()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(new ImportPreview("p2", "caveman-main", ImportTarget.Project, "app", [], ["caveman"], [], 0));

        dialog.Title.ShouldBe("Import a skill");
        Text(dialog.Body).ShouldBe($"From caveman-main into {AppIdentity.ProjectFolderName}/ in this project: the skill caveman.");
        dialog.FindingRows.Select(row => (row.Count, row.Text)).ShouldBe([(1, "skill to import")]);
    }

    [Fact]
    public void With_flagged_lines_the_answers_are_Cancel_focused_Import_as_written_and_Import_and_rewrite_filled_under_the_Rewrite_line()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview);

        dialog.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe(
            [("Cancel", DialogButtonKind.Ghost), ("Import as written", DialogButtonKind.Raised), ("Import and rewrite", DialogButtonKind.Filled)]);
        (dialog.FocusedButton, dialog.CancelButton).ShouldBe((0, 0));
        Text(dialog.Note!).ShouldBe("Rewrite adds a short \"In Saffron\" note to each of those files and compares with HEAD where they compare with a base branch. Their own words are left alone.");
        ImportSentences.Answer(dialog, 0).ShouldBe(ImportChoice.Cancel);
        ImportSentences.Answer(dialog, 1).ShouldBe(ImportChoice.AsWritten);
        ImportSentences.Answer(dialog, 2).ShouldBe(ImportChoice.Rewrite);
    }

    [Fact]
    public void With_no_flagged_line_the_answers_are_Cancel_and_Import_filled_and_there_is_no_Rewrite_line()
    {
        DialogRequest plain = ImportSentences.PreviewDialog(Preview with { ConflictLines = 0, Notices = [] });

        plain.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe([("Cancel", DialogButtonKind.Ghost), ("Import", DialogButtonKind.Filled)]);
        plain.Note.ShouldBeNull();
        ImportSentences.Answer(plain, 1).ShouldBe(ImportChoice.AsWritten);
    }

    [Fact]
    public void A_folder_with_nothing_in_it_says_what_was_looked_for_and_offers_another_folder()
    {
        DialogRequest dialog = ImportSentences.NothingDialog("~/code/billing");

        // DQ-106: the folder the person picked, and what Saffron looks for by its shape (an agent file or a SKILL.md alike).
        dialog.Title.ShouldBe("Nothing to import here");
        Text(dialog.Body).ShouldBe("Saffron looked in ~/code/billing for agent and skill files: Markdown files that start with a name and a description. It found none.");
        dialog.Body.Where(run => run.Style == DialogRunStyle.Literal).Select(run => run.Text).ShouldBe(["~/code/billing"]);
        dialog.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe([("Pick another folder…", DialogButtonKind.Raised), ("Close", DialogButtonKind.Filled)]);
        (dialog.FocusedButton, dialog.CancelButton).ShouldBe((1, 1));
        ImportSentences.Answer(dialog, 0).ShouldBe(ImportChoice.PickAnother);
        ImportSentences.Answer(dialog, 1).ShouldBe(ImportChoice.Cancel);
    }

    [Fact]
    public void A_preview_with_nothing_to_write_names_its_findings_and_closes()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with { Agents = [], Skills = [] });

        dialog.Title.ShouldBe("Nothing to import here");
        dialog.Buttons.Select(button => button.Text).ShouldBe(["Pick another folder…", "Close"]);
        dialog.FindingRows.ShouldNotBeEmpty();
        ImportSentences.Answer(dialog, 1).ShouldBe(ImportChoice.Cancel);
    }

    [Fact]
    public void A_name_from_the_folder_is_shown_without_its_control_characters()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with { Agents = ["evil\u202Ename"] });

        dialog.FindingRows[0].Names.ShouldBe(["evil\uFFFDname"]);
    }

    [Fact]
    public void A_name_is_cleaned_and_cut_by_code_point()
    {
        // Infosec L-5 (2026-12-07 answers): a tag character outside the basic plane and the line and paragraph separators
        // are hidden too, and the cut never leaves half of a surrogate pair.
        ImportSentences.Clean("a\U000E0041b\u2028c\u2029d").ShouldBe("a\uFFFDb\uFFFDc\uFFFDd");
        ImportSentences.Clean(new string('a', 63) + "\U0001F600b").ShouldBe(new string('a', 63) + "\U0001F600");
    }

    [Theory]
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

    [Fact]
    public async Task Nothing_to_import_offers_another_folder_which_opens_the_picker_again()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Folders.Answer = "/home/someone/notes-site";
        harness.World.Threads.ImportPreview = new ImportRefused(ImportRefusal.NothingToImport, "notes-site");

        Task<bool> flow = workspace.ImportFromFolderAsync(new ScratchpadSource());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Dialogs.Current!.Title.ShouldBe("Nothing to import here");
        harness.World.Threads.ImportPreview = Preview;
        harness.Dialogs.Choose(0);
        await harness.Ui.Until(() => harness.Dialogs.Current?.Title == "Import agents");
        harness.Dialogs.Choose(0);

        (await flow).ShouldBeFalse();
        harness.Folders.Opened.ShouldBe(2);
        harness.World.Threads.Imports.ShouldBeEmpty();
    }
}
