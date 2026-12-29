using System.Text;
using Microsoft.Win32.SafeHandles;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>
/// Review of stream A, Majors 1 and 4 and Minors 5 and 10: the file view's checks on the open file, each shown to hold when the
/// folder is changed in the window a running command has, and a root never widened by a link below its base.
/// </summary>
public sealed class ThreadFileViewTests : IDisposable
{
    private readonly string _root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-file-view-").FullName)!;
    private readonly string _working;
    private readonly string _outside;

    public ThreadFileViewTests()
    {
        _working = Path.Combine(_root, "working");
        _outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(Path.Combine(_working, "docs"));
        Directory.CreateDirectory(Path.Combine(_outside, "docs"));
        File.WriteAllText(Path.Combine(_working, "docs", "brief.md"), "In the thread.\n");
        File.WriteAllText(Path.Combine(_outside, "docs", "brief.md"), "Not the thread's.\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task<FileViewResult> ReadAsync(string path, FileViewWindows? windows = null, params FileViewRoot[] roots) =>
        ThreadFileView.ReadAsync(path, roots.Length == 0 ? [new FileViewRoot(_working)] : roots, OpenPlainFile, Token, windows);

    // As a platform without statx opens: the tests here change folders, never swap in a pipe (Saffron.Platform.Linux.Tests does).
    private static FileOpening OpenPlainFile(string root, string relative)
    {
        string path = Path.Combine(root, relative);
        try
        {
            return new FileOpening(File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        }
        catch (UnauthorizedAccessException)
        {
            return FileOpening.Refused(FileOpenRefusal.NotAllowed);
        }
        catch (IOException)
        {
            return FileOpening.Refused(FileOpenRefusal.NotRegular);
        }
    }

    [Fact]
    public async Task A_handle_the_stream_cannot_take_is_closed()
    {
        // Review of R-070's fix: until the stream owns it, the handle is the view's to close.
        SafeFileHandle unusable = new(-1, ownsHandle: true);

        await Should.ThrowAsync<ArgumentException>(() => ThreadFileView.ReadAsync("docs/brief.md", [new FileViewRoot(_working)], (_, _) => new FileOpening(unusable), Token));

        unusable.IsClosed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_folder_is_refused_as_a_folder()
    {
        // DQ-199: a folder has its own sentence.
        (await ReadAsync("docs")).ShouldBe(new FileViewRefused(FileViewRefusal.Folder));
    }

    [Theory]
    [InlineData(FileOpenRefusal.NotAllowed, FileViewRefusal.NotAllowed)]
    [InlineData(FileOpenRefusal.Folder, FileViewRefusal.Folder)]
    [InlineData(FileOpenRefusal.NotRegular, FileViewRefusal.NotAFile)]
    [InlineData(FileOpenRefusal.Missing, FileViewRefusal.Missing)]
    [InlineData(FileOpenRefusal.Outside, FileViewRefusal.OutsideThread)]
    public async Task What_the_open_refused_is_the_reason_given(FileOpenRefusal opened, FileViewRefusal reason)
    {
        // DQ-199: permission denied, a folder and a pipe or device each say their own sentence.
        File.WriteAllText(Path.Combine(_working, "docs", "plan.md"), "plan");

        (await ThreadFileView.ReadAsync("docs/plan.md", [new FileViewRoot(_working)], (_, _) => FileOpening.Refused(opened), Token))
            .ShouldBe(new FileViewRefused(reason));
    }

    [Fact]
    public async Task Hidden_characters_in_a_file_are_drawn_as_the_replacement_character()
    {
        File.WriteAllText(Path.Combine(_working, "docs", "trick.txt"), "abc\u202Edef\u200B\U000E0041\n\tx\n");

        (await ReadAsync("docs/trick.txt")).ShouldBe(new FileViewText("abc\uFFFDdef\uFFFD\uFFFD\n\tx\n", IsMarkdown: false) { OpenedName = "trick.txt" });
    }

    [Fact]
    public async Task Windows_line_endings_are_read_as_line_feeds_not_as_hidden_characters()
    {
        File.WriteAllText(Path.Combine(_working, "docs", "crlf.txt"), "one\r\ntwo\rthree\n");

        (await ReadAsync("docs/crlf.txt")).ShouldBe(new FileViewText("one\ntwo\nthree\n", IsMarkdown: false) { OpenedName = "crlf.txt" });
    }

    [Theory]
    [InlineData("docs/brief.md\n")]
    [InlineData("docs/\u001Bbrief.md")]
    [InlineData("docs/\u0085brief.md")]
    public async Task A_path_with_a_control_character_is_refused_before_anything_is_looked_at(string path)
    {
        (await ReadAsync(path)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_between_the_checks_and_the_open_is_refused()
    {
        FileViewWindows windows = new(BeforeOpen: () =>
        {
            Directory.Move(Path.Combine(_working, "docs"), Path.Combine(_working, "docs-old"));
            Directory.CreateSymbolicLink(Path.Combine(_working, "docs"), Path.Combine(_outside, "docs"));
        });

        (await ReadAsync("docs/brief.md", windows)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_into_a_git_folder_before_the_open_is_refused()
    {
        string git = Path.Combine(_working, ".git", "docs");
        Directory.CreateDirectory(git);
        File.WriteAllText(Path.Combine(git, "brief.md"), "[core]\n");
        FileViewWindows windows = new(BeforeOpen: () =>
        {
            Directory.Move(Path.Combine(_working, "docs"), Path.Combine(_working, "docs-old"));
            Directory.CreateSymbolicLink(Path.Combine(_working, "docs"), git);
        });

        (await ReadAsync("docs/brief.md", windows)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task A_file_that_grows_past_the_limit_after_its_size_is_read_is_too_large()
    {
        string path = Path.Combine(_working, "docs", "brief.md");
        FileViewWindows windows = new(AfterSize: () => File.AppendAllText(path, new string('a', FileViewText.MaxBytes)));

        (await ReadAsync("docs/brief.md", windows)).ShouldBe(new FileViewRefused(FileViewRefusal.TooLarge));
    }

    [Fact]
    public async Task A_file_that_grows_a_little_after_its_size_is_read_is_shown_whole()
    {
        string path = Path.Combine(_working, "docs", "brief.md");
        FileViewWindows windows = new(AfterSize: () => File.AppendAllText(path, "More.\n"));

        (await ReadAsync("docs/brief.md", windows)).ShouldBeOfType<FileViewText>().ShouldSatisfyAllConditions(file => file.Text.ShouldBe("In the thread.\nMore.\n"), file => file.IsMarkdown.ShouldBeTrue());
    }

    [Fact]
    public async Task A_folder_below_a_roots_base_that_is_a_link_is_not_a_root()
    {
        string project = Path.Combine(_root, "project");
        Directory.CreateDirectory(Path.Combine(project, ".saffron"));
        Directory.CreateSymbolicLink(Path.Combine(project, ".saffron", "reports"), _outside);

        (await ReadAsync(Path.Combine(_outside, "docs", "brief.md"), windows: null, new FileViewRoot(_working), new FileViewRoot(project, ".saffron/reports")))
            .ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task A_linked_saffron_folder_above_reports_is_not_a_root_either()
    {
        string project = Path.Combine(_root, "project");
        Directory.CreateDirectory(Path.Combine(_outside, "reports"));
        File.WriteAllText(Path.Combine(_outside, "reports", "r.md"), "Not the thread's.\n");
        Directory.CreateDirectory(project);
        Directory.CreateSymbolicLink(Path.Combine(project, ".saffron"), _outside);

        (await ReadAsync(Path.Combine(_outside, "reports", "r.md"), windows: null, new FileViewRoot(_working), new FileViewRoot(project, ".saffron/reports")))
            .ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task A_link_in_a_roots_base_is_trusted()
    {
        string linked = Path.Combine(_root, "linked-project");
        Directory.CreateSymbolicLink(linked, _working);

        (await ReadAsync("docs/brief.md", windows: null, new FileViewRoot(linked))).ShouldBeOfType<FileViewText>().ShouldSatisfyAllConditions(file => file.Text.ShouldBe("In the thread.\n"), file => file.IsMarkdown.ShouldBeTrue());
    }

    [Fact]
    public async Task A_byte_order_mark_is_not_part_of_the_text()
    {
        File.WriteAllBytes(Path.Combine(_working, "docs", "bom.txt"), [.. Encoding.UTF8.GetPreamble(), .. "Text.\n"u8.ToArray()]);

        (await ReadAsync("docs/bom.txt")).ShouldBe(new FileViewText("Text.\n", IsMarkdown: false) { OpenedName = "bom.txt" });
    }

    [Fact]
    public async Task A_markdown_file_comes_with_its_blocks_and_any_other_without()
    {
        // Feature 0050, AC-11: the engine parses it, with the replies' parser.
        File.WriteAllText(Path.Combine(_working, "docs", "plan.md"), "# Plan\n\nText\u202E.\n");
        File.WriteAllText(Path.Combine(_working, "docs", "plan.txt"), "# Plan\n");

        FileViewText plan = (await ReadAsync("docs/plan.md")).ShouldBeOfType<FileViewText>();

        plan.Blocks.Select(block => (block.Kind, block.Spans.Single().Text)).ShouldBe([(TextBlockKind.Heading, "Plan"), (TextBlockKind.Paragraph, "Text\uFFFD.")]);
        (await ReadAsync("docs/plan.txt")).ShouldBeOfType<FileViewText>().Blocks.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("docs/plan.md", false)]
    [InlineData("docs/my-agents.md", false)]
    [InlineData("docs/AGENTS.md", true)]
    [InlineData("docs/claude.md", true)]
    [InlineData("docs/Skill.md", true)]
    [InlineData(".saffron/agents/a.md", true)]
    [InlineData(".Claude/rules/a.md", true)]
    [InlineData("sub/.opencode/a.md", true)]
    [InlineData(".agents/skills/x/notes.md", true)]
    [InlineData("claude/a.md", false)]
    [InlineData(".saffron.md", false)]
    public async Task A_file_that_instructs_agents_says_so(string path, bool instructs)
    {
        // Feature 0050, AC-11a, 4.
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_working, path))!);
        File.WriteAllText(Path.Combine(_working, path), "text");

        (await ReadAsync(path)).ShouldBeOfType<FileViewText>().InstructsAgents.ShouldBe(instructs);
    }

    [Fact]
    public async Task It_is_told_from_where_the_file_really_is_not_from_the_path_that_was_asked_for()
    {
        Directory.CreateDirectory(Path.Combine(_working, ".claude"));
        File.WriteAllText(Path.Combine(_working, ".claude", "rules.md"), "text");
        File.CreateSymbolicLink(Path.Combine(_working, "docs", "notes.md"), Path.Combine(_working, ".claude", "rules.md"));

        FileViewText read = (await ReadAsync("docs/notes.md")).ShouldBeOfType<FileViewText>();
        read.InstructsAgents.ShouldBeTrue();
        read.OpenedName.ShouldBe("rules.md", "a waiting card can name the file by it (AC-11a, 3)");
    }
}
