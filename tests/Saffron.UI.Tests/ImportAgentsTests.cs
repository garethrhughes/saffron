using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0009, section 7, as the designer drew it (AgentsSheet, DQ-87, simplified after review): the import item, the 600 px preview dialog, its checkbox and its answers.</summary>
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
    public void The_findings_are_three_rows_what_comes_in_what_was_left_out_or_changed_and_the_flagged_lines_last_in_warn()
    {
        // DQ-87, simplified after the owner's review: three rows, each opening to its list; only the flagged lines in warn.
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview);

        dialog.Warnings.ShouldBeEmpty();
        dialog.FindingRows.Select(row => (row.Mark, row.Count, row.Text)).ShouldBe(
        [
            (DialogFindingMark.Ok, 3, "agents and skills to import"),
            (DialogFindingMark.Info, 9, "things left out or changed on the way in"),
            (DialogFindingMark.Warn, 11, "lines tell agents to commit, push or open pull requests"),
        ]);
        dialog.FindingRows.Select(row => row.IsOpen).ShouldBe([false, false, false]);
        dialog.FindingRows.Select(row => row.OnePerLine).ShouldBe([false, true, false]);
    }

    [Fact]
    public void Each_row_opens_to_its_list_and_DQ_107s_kinds_are_lines_of_the_second_in_the_frames_order()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with
        {
            Notices = [.. Preview.Notices, new ImportNotice(ImportNoticeKind.DescriptionShortened, "architect", "1024"), new ImportNotice(ImportNoticeKind.DescriptionShortened, "infosec", "1024")],
        });

        dialog.FindingRows[0].Names.ShouldBe(["developer", "reviewer", "engineering-rules (from RULES.md, rules/, templates/)"]);
        dialog.FindingRows[1].Count.ShouldBe(11);
        dialog.FindingRows[1].Names.ShouldBe(
        [
            "2 agents not imported, as they drive other agents and workflows do that here: create-feature, jira-feature",
            "1 agent returns only a summary, as its role isn't one Saffron knows: release",
            "1 tool or model left out, not on Saffron's list or not offered by the provider: WebFetch (reviewer, infosec)",
            "2 descriptions cut to 1,024 characters: architect, infosec",
            "3 links to files outside the folder not brought in: architect, design",
            "1 file kept as it is, changed since an earlier import: design",
            "1 file Saffron can't read, not text or not UTF-8: broken (agents/broken.md, line 1: The file does not start with front matter (a line of ---).)",
        ]);
        dialog.FindingRows[2].Names.ShouldBe(["engineering-rules (4)", "developer (7)"]);
    }

    [Fact]
    public void A_problem_detail_is_cut_to_240_code_points_infosec_L1()
    {
        // Infosec L-1 (commit 94cb36a): a problem's detail can echo a front-matter name of any length; it is cut like
        // the other engine sentences so one file cannot push the checkbox and buttons off the dialog.
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with
        {
            Notices = [new ImportNotice(ImportNoticeKind.Problem, "long", "The name " + new string('x', 5000) + " is not allowed.")],
        });

        string line = dialog.FindingRows[1].Names.ShouldHaveSingleItem();
        line.ShouldBe("1 file Saffron can't read, not text or not UTF-8: long (The name " + new string('x', 231) + ")");
    }

    [Fact]
    public void A_skills_git_folder_left_out_is_a_line_of_the_second_row_naming_the_skill_infosec_3e_M2()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(new ImportPreview(
            "p2", "caveman-main", ImportTarget.Project, "app", [], ["caveman"], [new ImportNotice(ImportNoticeKind.GitFolderLeftOut, "caveman")], 0));

        DialogFinding row = dialog.FindingRows[^1];
        (row.Mark, row.Count, row.Text).ShouldBe((DialogFindingMark.Info, 1, "thing left out or changed on the way in"));
        row.Names.ShouldBe(["1 git folder left out: caveman"]);
    }

    [Fact]
    public void An_agent_left_without_the_shared_skill_is_a_line_of_the_second_row_naming_the_agent()
    {
        // Review of the 0001 fixes, item 1: an agent with no Read is imported without engineering-rules.
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with
        {
            Notices = [new ImportNotice(ImportNoticeKind.SharedSkillLeftOut, "scout")],
        });

        dialog.FindingRows.Single(row => row.Text.Contains("left out or changed", StringComparison.Ordinal)).Names.ShouldBe(["1 agent left without the shared rules, as it has no Read to read them with: scout"]);
    }

    [Fact]
    public void An_agent_that_writes_without_Read_is_a_line_of_the_second_row_saying_it_wont_load_until_Read_is_added()
    {
        // Feature 0032, AC-3 (ADR 0073, point 2): the preview shows the problem; Saffron never adds Read.
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with
        {
            Notices = [new ImportNotice(ImportNoticeKind.WritesWithoutRead, "scout"), new ImportNotice(ImportNoticeKind.WritesWithoutRead, "fixer")],
        });

        dialog.FindingRows.Single(row => row.Text.Contains("left out or changed", StringComparison.Ordinal)).Names.ShouldBe(
            ["2 agents won't load until Read is added to their tools, as they can write or edit files: scout, fixer"]);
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
    public void With_flagged_lines_a_checkbox_on_adds_the_note_and_the_answers_are_Cancel_focused_and_Import_filled()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview);

        dialog.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe([("Cancel", DialogButtonKind.Ghost), ("Import", DialogButtonKind.Filled)]);
        (dialog.FocusedButton, dialog.CancelButton).ShouldBe((0, 0));
        dialog.Check.ShouldBe(new DialogCheck("Add an \"In Saffron\" note to those files", "So agents leave committing to you. Their own words are left alone.", IsChecked: true));
        ImportSentences.Answer(dialog, new DialogAnswer(0, true)).ShouldBe(ImportChoice.Cancel);
        ImportSentences.Answer(dialog, new DialogAnswer(1, true)).ShouldBe(ImportChoice.Rewrite);
        ImportSentences.Answer(dialog, new DialogAnswer(1, false)).ShouldBe(ImportChoice.AsWritten);
    }

    [Fact]
    public void With_no_flagged_line_there_is_no_checkbox_and_Import_imports_as_written()
    {
        DialogRequest plain = ImportSentences.PreviewDialog(Preview with { ConflictLines = 0, Notices = [] });

        plain.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe([("Cancel", DialogButtonKind.Ghost), ("Import", DialogButtonKind.Filled)]);
        plain.Check.ShouldBeNull();
        plain.FindingRows.Select(row => (row.Count, row.Text, row.IsOpen)).ShouldBe([(3, "agents and skills to import", true)]);
        ImportSentences.Answer(plain, new DialogAnswer(1, true)).ShouldBe(ImportChoice.AsWritten);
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
        ImportSentences.Answer(dialog, new DialogAnswer(0, false)).ShouldBe(ImportChoice.PickAnother);
        ImportSentences.Answer(dialog, new DialogAnswer(1, false)).ShouldBe(ImportChoice.Cancel);
    }

    [Fact]
    public void A_preview_with_nothing_to_write_names_its_findings_and_closes()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with { Agents = [], Skills = [] });

        dialog.Title.ShouldBe("Nothing to import here");
        dialog.Buttons.Select(button => button.Text).ShouldBe(["Pick another folder…", "Close"]);
        dialog.FindingRows.ShouldNotBeEmpty();
        ImportSentences.Answer(dialog, new DialogAnswer(1, false)).ShouldBe(ImportChoice.Cancel);
    }

    [Fact]
    public void A_name_from_the_folder_is_shown_without_its_control_characters()
    {
        DialogRequest dialog = ImportSentences.PreviewDialog(Preview with { Agents = ["evil\u202Ename"] });

        dialog.FindingRows[0].Names[0].ShouldBe("evil\uFFFDname");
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
        harness.Ui.Post(() => workspace.Apply(new([new Saffron.Contracts.Workspace.WorkspaceReset(harness.World.Workspace.Snapshot)])));
        await harness.Ui.RunAsync(() => workspace.NewScratchpadThreadAsync());
        await harness.Ui.Until(() => workspace.Current is NewThreadViewModel);
        NewThreadViewModel form = harness.Ui.Run(() => (NewThreadViewModel)workspace.Current!);

        await harness.Ui.RunAsync(() => form.ToggleAgentMenuCommand.ExecuteAsync(null));
        await harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);
        PopoverItem last = harness.Ui.Run(() => form.Menu.Shown[^1]);
        last.Label.ShouldBe(ImportSentences.Choice);
        last.IsPinned.ShouldBeTrue();

        harness.Folders.Answer = "/home/someone/code/saffron";
        harness.World.Threads.ImportPreview = Preview;
        last.Command!.Execute(null);
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Ui.Run(() => form.OpenMenu).ShouldBe(ChipMenu.None);
        harness.World.Threads.ImportPreviews.ShouldBe([(new ScratchpadSource(), "/home/someone/code/saffron")]);

        harness.Dialogs.IsChecked.ShouldBeTrue();
        harness.Ui.Post(() => harness.Dialogs.Choose(1));
        await harness.Ui.Until(() => harness.World.Threads.Imports.Count == 1 && form.OpenMenu == ChipMenu.Agent);
        harness.World.Threads.Imports.ShouldBe([("p1", true)]);
    }

    [Fact]
    public async Task The_checkbox_turned_off_imports_as_written()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Folders.Answer = "/home/someone/code/saffron";
        harness.World.Threads.ImportPreview = Preview;

        Task<bool> flow = harness.Ui.Run(() => workspace.ImportFromFolderAsync(new ScratchpadSource()));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Dialogs.ToggleCheck();
        harness.Dialogs.IsChecked.ShouldBeFalse();
        harness.Ui.Post(() => harness.Dialogs.Choose(1));

        (await flow).ShouldBeTrue();
        harness.World.Threads.Imports.ShouldBe([("p1", false)]);
    }

    [Fact]
    public async Task Cancel_imports_nothing_and_a_failure_is_said_in_a_dialog()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Apply(new([new Saffron.Contracts.Workspace.WorkspaceReset(harness.World.Workspace.Snapshot)])));
        await harness.Ui.RunAsync(() => workspace.NewScratchpadThreadAsync());
        await harness.Ui.Until(() => workspace.Current is NewThreadViewModel);
        NewThreadViewModel form = harness.Ui.Run(() => (NewThreadViewModel)workspace.Current!);
        harness.Folders.Answer = "/home/someone/code/saffron";
        harness.World.Threads.ImportPreview = Preview;

        Task cancelled = harness.Ui.Run(() => workspace.ImportAgentsAsync(form, new ScratchpadSource()));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Dialogs.Choose(0));
        await cancelled;
        harness.World.Threads.Imports.ShouldBeEmpty();

        harness.World.Threads.ImportResult = new ImportFailed(ImportRefusal.SourceChanged);
        Task failed = harness.Ui.Run(() => workspace.ImportAgentsAsync(form, new ScratchpadSource()));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Dialogs.Choose(1));
        await harness.Ui.Until(() => harness.Dialogs.Current?.Buttons.Count == 1);
        Text(harness.Dialogs.Current!.Body).ShouldContain("changed after the preview");
        harness.Ui.Post(() => harness.Dialogs.Choose(0));
        await failed;
    }

    [Fact]
    public async Task Nothing_to_import_offers_another_folder_which_opens_the_picker_again()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Folders.Answer = "/home/someone/notes-site";
        harness.World.Threads.ImportPreview = new ImportRefused(ImportRefusal.NothingToImport, "notes-site");

        Task<bool> flow = harness.Ui.Run(() => workspace.ImportFromFolderAsync(new ScratchpadSource()));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Dialogs.Current!.Title.ShouldBe("Nothing to import here");
        harness.World.Threads.ImportPreview = Preview;
        harness.Ui.Post(() => harness.Dialogs.Choose(0));
        await harness.Ui.Until(() => harness.Dialogs.Current?.Title == "Import agents");
        harness.Ui.Post(() => harness.Dialogs.Choose(0));

        (await flow).ShouldBeFalse();
        harness.Folders.Opened.ShouldBe(2);
        harness.World.Threads.Imports.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cancel_lets_go_of_the_preview()
    {
        // Review 0001, 3c m-1: a preview the dialog does not import is not held for its ten minutes.
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Folders.Answer = "/home/someone/code/saffron";
        harness.World.Threads.ImportPreview = Preview;

        Task<bool> flow = harness.Ui.Run(() => workspace.ImportFromFolderAsync(new ScratchpadSource()));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Dialogs.Choose(0));

        (await flow).ShouldBeFalse();
        harness.World.Threads.DiscardedImports.ShouldBe(["p1"]);
    }

    [Fact]
    public async Task Picking_another_folder_lets_go_of_the_preview_before_it()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Folders.Answer = "/home/someone/code/saffron";
        harness.World.Threads.ImportPreview = Preview with { Agents = [], Skills = [] };

        Task<bool> flow = harness.Ui.Run(() => workspace.ImportFromFolderAsync(new ScratchpadSource()));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.World.Threads.ImportPreview = Preview with { Id = "p2" };
        harness.Ui.Post(() => harness.Dialogs.Choose(0));
        await harness.Ui.Until(() => harness.Dialogs.Current?.Title == "Import agents");
        harness.World.Threads.DiscardedImports.ShouldBe(["p1"]);
        harness.Ui.Post(() => harness.Dialogs.Choose(0));

        (await flow).ShouldBeFalse();
        harness.World.Threads.DiscardedImports.ShouldBe(["p1", "p2"]);
    }

    [Fact]
    public async Task An_import_that_stopped_part_way_names_what_was_written_and_counts_as_imported()
    {
        // Review 0001, 3c m-2: what was written is said, and the caller refreshes its list (the flow returns true).
        using Harness harness = new();
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Folders.Answer = "/home/someone/code/saffron";
        harness.World.Threads.ImportPreview = Preview;
        harness.World.Threads.ImportResult = new ImportPartial(["developer"], ["engineering-rules"]);

        Task<bool> flow = harness.Ui.Run(() => workspace.ImportFromFolderAsync(new ScratchpadSource()));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Dialogs.Choose(1));
        await harness.Ui.Until(() => harness.Dialogs.Current?.Buttons.Count == 1);
        Text(harness.Dialogs.Current!.Body).ShouldBe("A file couldn't be written to ~/" + AppIdentity.GlobalFolderName + "/, so the import stopped part way. Imported: developer, engineering-rules.");
        harness.Ui.Post(() => harness.Dialogs.Choose(0));

        (await flow).ShouldBeTrue();
        harness.World.Threads.DiscardedImports.ShouldBeEmpty();
    }

    [Fact]
    public void A_long_list_of_what_was_written_is_cut_with_a_count_of_the_rest()
    {
        DialogRequest dialog = ImportSentences.PartialDialog(new ImportPartial(["a", "b", "c", "d", "e", "f", "g"], []), ImportTarget.Project);

        Text(dialog.Body).ShouldBe("A file couldn't be written to " + AppIdentity.ProjectFolderName + "/, so the import stopped part way. Imported: a, b, c, d, e and 2 more.");
    }
}
