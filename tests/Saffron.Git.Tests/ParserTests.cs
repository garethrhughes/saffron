using System.Text;
using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0005, sections 8.1 and 8.2: the two parsers, on the bytes git prints. Names and content are an agent's.</summary>
public sealed class ParserTests
{
    private static readonly string A = new('a', 40);
    private static readonly string B = new('b', 40);
    private static readonly string Zero = new('0', 40);

    private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);

    [Fact]
    public void A_raw_list_is_read_entry_by_entry_with_the_paths_bytes()
    {
        byte[] output = Bytes(
            $":100644 100644 {A} {B} M\0src/a.txt\0:000000 100755 {Zero} {A} A\0new\nline \"q\"\0:100644 000000 {A} {Zero} D\0bad\xFFname\0"
            + $":100644 120000 {A} {B} T\0typed\0:000000 000000 {Zero} {Zero} U\0unmerged\0:160000 160000 {A} {B} M\0mod\0");

        IReadOnlyList<ChangedEntry> entries = RawDiffParser.Parse(output).ShouldNotBeNull();

        entries.Select(entry => (entry.Change, entry.OldMode, entry.NewMode, entry.OldId, entry.NewId, Encoding.Latin1.GetString(entry.Path.Span))).ShouldBe(
        [
            (RawChange.Modified, "100644", "100644", A, B, "src/a.txt"), (RawChange.Added, "000000", "100755", Zero, A, "new\nline \"q\""),
            (RawChange.Deleted, "100644", "000000", A, Zero, "bad\xFFname"), (RawChange.TypeChanged, "100644", "120000", A, B, "typed"),
            (RawChange.Other, "000000", "000000", Zero, Zero, "unmerged"), (RawChange.Modified, "160000", "160000", A, B, "mod"),
        ]);
        RawDiffParser.Parse([]).ShouldNotBeNull().ShouldBeEmpty();

        string long256 = new('c', 64);
        RawDiffParser.Parse(Bytes($":100644 100644 {long256} {long256} M\0x\0")).ShouldNotBeNull().Single().OldId.ShouldBe(long256);
    }

    [Fact]
    public void A_rename_names_both_paths_its_old_one_first()
    {
        // The score follows the R, then the path it had and the path it has (DQ-65).
        byte[] output = Bytes($":100644 100644 {A} {B} R087\0src/registry.ts\0src/provider-registry.ts\0:100644 100644 {A} {B} M\0next\0");

        IReadOnlyList<ChangedEntry> entries = RawDiffParser.Parse(output).ShouldNotBeNull();

        entries.Select(entry => (entry.Change, Encoding.Latin1.GetString(entry.OldPath.Span), Encoding.Latin1.GetString(entry.Path.Span))).ShouldBe(
            [(RawChange.Renamed, "src/registry.ts", "src/provider-registry.ts"), (RawChange.Modified, string.Empty, "next")]);
    }

    [Theory]
    [InlineData(":100644 100644 A B R100|old|")]
    [InlineData(":100644 100644 A B R100|old||")]
    [InlineData(":100644 100644 A B R100|old")]
    [InlineData(":100644 100644 A B R100||new|")]
    public void A_rename_without_both_paths_is_refused_whole(string shape)
    {
        string output = shape.Replace('|', '\0').Replace(" A ", $" {A} ", StringComparison.Ordinal).Replace(" B", $" {B}", StringComparison.Ordinal);

        RawDiffParser.Parse(Bytes(output)).ShouldBeNull();
    }

    [Theory]
    [InlineData("100644 100644 A B M|x|")]
    [InlineData(":100644 100644 A B M|x")]
    [InlineData(":100644 100644 A B M|")]
    [InlineData(":100644 100644 A B M||")]
    [InlineData(":100644 100644 A B|x|")]
    [InlineData(":100644 100644 A B M extra|x|")]
    [InlineData(":10064 100644 A B M|x|")]
    [InlineData(":100648 100644 A B M|x|")]
    [InlineData(":100644 100644 A short M|x|")]
    [InlineData(":100644 100644 A B M|x|garbage")]
    [InlineData(":100644 100644 A B M|x|:100644 100644 A B M|")]
    [InlineData("x|")]
    public void A_raw_list_that_is_not_what_git_prints_is_refused_whole(string shape)
    {
        // A bar stands for the NUL git prints.
        string output = shape.Replace('|', '\0').Replace(" A ", $" {A} ", StringComparison.Ordinal).Replace(" B", $" {B}", StringComparison.Ordinal).Replace("short", "abc", StringComparison.Ordinal);

        RawDiffParser.Parse(Bytes(output)).ShouldBeNull();
    }

    [Fact]
    public void A_patch_is_read_by_its_hunk_counts()
    {
        // A header (never parsed), a hunk with a count left out and words after the second @@, and a second hunk.
        string patch = "diff --git a/x b/x\nindex aaaa..bbbb 100644\n--- a/x\n+++ b/x\n@@ -1 +1,2 @@ void Main()\n-old\n+new\n+more\n@@ -10,3 +11,2 @@\n ten\n-eleven\n twelve\n";

        ParsedPatch parsed = PatchParser.Parse(Bytes(patch), 100, cut: false);

        parsed.Binary.ShouldBeFalse();
        parsed.TotalLines.ShouldBe(8);
        parsed.Lines.ShouldBe(
        [
            new PatchLine(PatchMarkers.Hunk, "@@ -1 +1,2 @@ void Main()", 1, 1),
            new PatchLine(PatchMarkers.Removed, "old", 1, null),
            new PatchLine(PatchMarkers.Added, "new", null, 1),
            new PatchLine(PatchMarkers.Added, "more", null, 2),
            new PatchLine(PatchMarkers.Hunk, "@@ -10,3 +11,2 @@", 10, 11),
            new PatchLine(PatchMarkers.Context, "ten", 10, 11),
            new PatchLine(PatchMarkers.Removed, "eleven", 11, null),
            new PatchLine(PatchMarkers.Context, "twelve", 12, 12),
        ]);
    }

    [Fact]
    public void Content_that_looks_like_a_header_is_content()
    {
        // Removed "-- a/x" prints as "--- a/x"; added "++ b/x" as "+++ b/x"; a context line may read "@@ -1 +1 @@" or
        // "diff --git"; an empty context line may come with no space at all (diff.suppressBlankEmpty).
        string patch = "diff --git a/x b/x\n--- a/x\n+++ b/x\n@@ -1,5 +1,5 @@\n--- a/x\n+++ b/x\n @@ -9 +9 @@\n\n diff --git a/y b/y\n \\ No newline at end of file\n";

        ParsedPatch parsed = PatchParser.Parse(Bytes(patch), 100, cut: false);

        parsed.Lines.ShouldBe(
        [
            new PatchLine(PatchMarkers.Hunk, "@@ -1,5 +1,5 @@", 1, 1),
            new PatchLine(PatchMarkers.Removed, "-- a/x", 1, null),
            new PatchLine(PatchMarkers.Added, "++ b/x", null, 1),
            new PatchLine(PatchMarkers.Context, "@@ -9 +9 @@", 2, 2),
            new PatchLine(PatchMarkers.Context, string.Empty, 3, 3),
            new PatchLine(PatchMarkers.Context, "diff --git a/y b/y", 4, 4),
            new PatchLine(PatchMarkers.Context, "\\ No newline at end of file", 5, 5),
        ]);
        parsed.TotalLines.ShouldBe(7);
    }

    [Fact]
    public void A_type_change_is_two_sections_and_the_second_header_is_skipped()
    {
        string patch = "diff --git a/f b/f\ndeleted file mode 100644\nindex aaaa..0000\n--- a/f\n+++ /dev/null\n@@ -1 +0,0 @@\n-a file\n"
            + "diff --git a/f b/f\nnew file mode 120000\nindex 0000..bbbb\n--- /dev/null\n+++ b/f\n@@ -0,0 +1 @@\n+target\n\\ No newline at end of file\n";

        ParsedPatch parsed = PatchParser.Parse(Bytes(patch), 100, cut: false, mostSections: 2);

        parsed.Lines.ShouldBe(
        [
            new PatchLine(PatchMarkers.Hunk, "@@ -1 +0,0 @@", 1, 0), new PatchLine(PatchMarkers.Removed, "a file", 1, null),
            new PatchLine(PatchMarkers.Hunk, "@@ -0,0 +1 @@", 0, 1), new PatchLine(PatchMarkers.Added, "target", null, 1),
            new PatchLine(PatchMarkers.Note, "No newline at end of file", null, null),
        ]);
    }

    [Fact]
    public void A_patch_with_more_sections_than_its_file_has_keeps_its_own_and_none_of_the_rest()
    {
        // Infosec L-1: the file "docs" deleted and "docs/run.sh" added, both matched by the path "docs". Git writes the
        // file's own section first (a file sorts before a folder of its name), so the file shows its own lines and
        // none of another file's (review 0001, design answers m-2: it was "can no longer be read").
        string patch = "diff --git a/docs b/docs\ndeleted file mode 100644\n--- a/docs\n+++ /dev/null\n@@ -1 +0,0 @@\n-a file\n"
            + "diff --git a/docs/run.sh b/docs/run.sh\nnew file mode 100755\n--- /dev/null\n+++ b/docs/run.sh\n@@ -0,0 +1 @@\n+#!/bin/sh\n";

        PatchParser.Parse(Bytes(patch), 100, cut: false).ShouldBe(
            new ParsedPatch(false, [new PatchLine(PatchMarkers.Hunk, "@@ -1 +0,0 @@", 1, 0), new PatchLine(PatchMarkers.Removed, "a file", 1, null)], 2), Same);
        PatchParser.Parse(Bytes(patch + patch), 100, cut: false, mostSections: 2).TotalLines.ShouldBe(4);
    }

    [Fact]
    public void A_patch_whose_first_section_is_another_paths_is_refused()
    {
        // Review of the 0001 fixes, item 7 (infosec L-3): git's file-before-folder order is checked, not trusted.
        string patch = "diff --git a/docs/run.sh b/docs/run.sh\nnew file mode 100755\n--- /dev/null\n+++ b/docs/run.sh\n@@ -0,0 +1 @@\n+#!/bin/sh\n";

        Should.Throw<FormatException>(() => PatchParser.Parse(Bytes(patch), 100, cut: false, path: Bytes("docs")));
    }

    [Theory]
    [InlineData("docs", "diff --git a/docs b/docs")]
    [InlineData("two words", "diff --git a/two words b/two words")]
    [InlineData("tab\there", "diff --git \"a/tab\\there\" \"b/tab\\there\"")]
    [InlineData("quote\"d", "diff --git \"a/quote\\\"d\" \"b/quote\\\"d\"")]
    [InlineData("caf\u00C3\u00A9", "diff --git \"a/caf\\303\\251\" \"b/caf\\303\\251\"")]
    [InlineData("caf\u00C3\u00A9", "diff --git a/caf\u00C3\u00A9 b/caf\u00C3\u00A9")]
    public void A_first_section_for_the_entrys_own_path_is_read_in_git_quoted_form_or_plain(string path, string header)
    {
        string patch = header + "\ndeleted file mode 100644\n@@ -1 +0,0 @@\n-x\n";

        PatchParser.Parse(Bytes(patch), 100, cut: false, path: Bytes(path)).TotalLines.ShouldBe(2);
    }

    [Fact]
    public void A_note_follows_the_line_it_is_about_inside_a_hunk_too()
    {
        string patch = "--- a/x\n+++ b/x\n@@ -1,2 +1,2 @@\n first\n-last\n\\ No newline at end of file\n+last\n";

        PatchParser.Parse(Bytes(patch), 100, cut: false).Lines.Select(line => line.Marker).ShouldBe(
            [PatchMarkers.Hunk, PatchMarkers.Context, PatchMarkers.Removed, PatchMarkers.Note, PatchMarkers.Added]);
    }

    [Fact]
    public void Binary_mode_only_and_empty_patches_have_no_lines()
    {
        PatchParser.Parse(Bytes("diff --git a/i b/i\nindex aaaa..bbbb 100644\nBinary files a/i and b/i differ\n"), 100, cut: false).ShouldBe(new ParsedPatch(true, [], 0), Same);
        PatchParser.Parse(Bytes("diff --git a/s b/s\nold mode 100644\nnew mode 100755\n"), 100, cut: false).ShouldBe(new ParsedPatch(false, [], 0), Same);
        PatchParser.Parse(Bytes("diff --git a/e b/e\nnew file mode 100644\nindex 0000..e69d\n"), 100, cut: false).ShouldBe(new ParsedPatch(false, [], 0), Same);
        PatchParser.Parse([], 100, cut: false).ShouldBe(new ParsedPatch(false, [], 0), Same);

        // A line of a file that reads "Binary files ..." is content, not the header's verdict.
        PatchParser.Parse(Bytes("--- a/x\n+++ b/x\n@@ -0,0 +1 @@\n+Binary files a and b differ\n"), 100, cut: false).Binary.ShouldBeFalse();
    }

    [Fact]
    public void Lines_beyond_the_bound_are_counted_and_half_a_line_at_a_cut_is_dropped()
    {
        string patch = "--- a/x\n+++ b/x\n@@ -0,0 +1,5 @@\n+one\n+two\n+three\n+fo";

        ParsedPatch bounded = PatchParser.Parse(Bytes(patch), 3, cut: false);
        ParsedPatch cut = PatchParser.Parse(Bytes(patch), 100, cut: true);

        bounded.Lines.Select(line => line.Text).ShouldBe(["@@ -0,0 +1,5 @@", "one", "two"]);
        bounded.TotalLines.ShouldBe(5);
        cut.Lines.Select(line => line.Text).ShouldBe(["@@ -0,0 +1,5 @@", "one", "two", "three"]);
        cut.TotalLines.ShouldBe(4);
        PatchParser.Parse(Bytes(patch), 0, cut: false).ShouldBe(new ParsedPatch(false, [], 5), Same);
    }

    [Fact]
    public void Bytes_that_are_not_utf8_become_the_replacement_character()
    {
        byte[] patch = [.. Bytes("--- a/x\n+++ b/x\n@@ -0,0 +1,2 @@\n+caf"), 0xC3, 0xA9, (byte)'\n', (byte)'+', 0xFF, (byte)'x', (byte)'\n'];

        PatchParser.Parse(patch, 100, cut: false).Lines.Skip(1).Select(line => line.Text).ShouldBe(["café", "�x"]);
    }

    [Theory]
    [InlineData("@@ -x +1 @@")]
    [InlineData("@@ -1 1 @@")]
    [InlineData("@@ -1,2 +1,2")]
    [InlineData("@@ -1, +1 @@")]
    [InlineData("@@ -99999999999 +1 @@")]
    public void A_hunk_header_that_is_not_one_is_refused(string header)
    {
        Should.Throw<FormatException>(() => PatchParser.Parse(Bytes("--- a/x\n+++ b/x\n" + header + "\n+x\n"), 100, cut: false));
    }

    private static readonly IEqualityComparer<ParsedPatch> Same = EqualityComparer<ParsedPatch>.Create(
        (left, right) => left!.Binary == right!.Binary && left.TotalLines == right.TotalLines && left.Lines.SequenceEqual(right.Lines));
}
