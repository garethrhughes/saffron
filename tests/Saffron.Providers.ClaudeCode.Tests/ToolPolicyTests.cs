using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Tools;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>Saffron's own verdict on a call, case by case (feature 0002, section 3.4; the review's and infosec's findings).</summary>
public sealed class ToolPolicyTests
{
    private const string Folder = Recorded.WorkingDirectory;

    private static ToolVerdict Verdict(string tool, string inputJson) => FolderToolPolicy.Verdict(tool, inputJson, FolderPolicy.Scratchpad(Folder), SpawnContract.GrantedTools);

    private static string FilePath(string path) => $$"""{"file_path":"{{path}}","content":"x"}""";

    /// <summary>Infosec F1: a write to a placeholder the CLI makes (V-10), or under its two placeholder folders, is Protected.</summary>
    [Theory]
    [InlineData("Write", ".env")]
    [InlineData("Write", Folder + "/.env.production")]
    [InlineData("Edit", "bunfig.toml")]
    [InlineData("Edit", ".npmrc")]
    [InlineData("Write", "package.json")]
    [InlineData("Write", "yarn.lock")]
    [InlineData("Write", "node_modules/x.js")]
    [InlineData("Write", "node_modules/.bin/claude")]
    [InlineData("Write", ".claude/settings.json")]
    [InlineData("Write", "sub/../.env.local")]
    [InlineData("Write", ".tool-versions")]
    [InlineData("Edit", Folder + "/.mise.toml")]
    [InlineData("Write", "mise.local.toml")]
    [InlineData("Write", "./.node-version")]
    [InlineData("Write", ".nvmrc")]
    [InlineData("Write", ".ruby-version")]
    public void A_write_to_a_placeholder_is_protected(string tool, string path) =>
        Verdict(tool, FilePath(path)).ShouldBe(ToolVerdict.Protected);

    [Theory]
    [InlineData("Read", ".env")]
    [InlineData("Write", "notes/.env")]
    [InlineData("Write", "env")]
    [InlineData("Write", ".envelope")]
    [InlineData("Write", "my_node_modules/x.js")]
    public void A_read_of_a_placeholder_or_a_write_to_a_name_like_one_is_allowed(string tool, string path) =>
        Verdict(tool, FilePath(path)).ShouldBe(ToolVerdict.Allowed);

    /// <summary>Infosec F5: a file tool whose path is missing or not a string names no path that can be checked, so it is outside.</summary>
    [Theory]
    [InlineData("Read", """{}""")]
    [InlineData("Edit", """{"old_string":"a","new_string":"b"}""")]
    [InlineData("Write", """{"file_path":null,"content":"x"}""")]
    [InlineData("Write", """{"file_path":5,"content":"x"}""")]
    [InlineData("Read", """{"file_path":["a.txt"]}""")]
    public void A_file_tool_without_a_string_path_is_outside(string tool, string inputJson) =>
        Verdict(tool, inputJson).ShouldBe(ToolVerdict.OutsideFolder);

    /// <summary>Feature 0040, AC-13: a connection's values are in its server's environment, which the user's other programs can read there. An agent can't.</summary>
    [Theory]
    [InlineData("Read", """{"file_path":"/proc/4242/environ"}""")]
    [InlineData("Read", """{"file_path":"/proc/self/../4242/environ"}""")]
    [InlineData("Grep", """{"pattern":"TOKEN","path":"/proc/4242"}""")]
    [InlineData("Glob", """{"pattern":"/proc/*/environ"}""")]
    public void The_environment_of_another_process_is_outside(string tool, string inputJson) =>
        Verdict(tool, inputJson).ShouldBe(ToolVerdict.OutsideFolder);

    /// <summary>Infosec N4 of the second round: a Grep or Glob whose <c>path</c> is there but not a string names no folder that can be checked.</summary>
    [Theory]
    [InlineData("Grep", """{"pattern":"x","path":5}""")]
    [InlineData("Grep", """{"pattern":"x","path":null}""")]
    [InlineData("Glob", """{"pattern":"*.txt","path":["/etc"]}""")]
    [InlineData("Glob", """{"pattern":"*.txt","path":{"p":"/etc"}}""")]
    public void A_search_whose_path_is_not_a_string_is_outside(string tool, string inputJson) =>
        Verdict(tool, inputJson).ShouldBe(ToolVerdict.OutsideFolder);

    /// <summary>Infosec N6 of the second round: an input the policy cannot read is outside, never an exception out of the tripwire.</summary>
    [Theory]
    [InlineData("Read", "not json")]
    [InlineData("Read", "[1,2]")]
    [InlineData("Glob", "")]
    [InlineData("Write", """{"file_path":"a\u0000b"}""")]
    public void An_input_the_policy_cannot_read_is_outside(string tool, string inputJson) =>
        Verdict(tool, inputJson).ShouldBe(ToolVerdict.OutsideFolder);

    /// <summary>
    /// Infosec F3, on real folders: the kernel follows a link before it applies the <c>..</c> after it, so
    /// <c>link/../x</c> is beside the link's target, not beside the link. Collapsing <c>..</c> first put it inside.
    /// </summary>
    [Theory]
    [InlineData("Read", "link/../secret")]
    [InlineData("Write", "link/../secret")]
    [InlineData("Read", "inner/link/../../secret")]
    [InlineData("Edit", "chain/../secret")]
    public void A_dot_dot_after_a_link_is_taken_from_the_links_target(string tool, string path)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links on real folders are checked on Unix only.");

        using RealFolders folders = new();
        folders.Link("link", folders.Deep);
        folders.Link("inner/link", folders.Deep);
        folders.Link("chain", "link");

        FolderToolPolicy.Verdict(tool, FilePath(path), FolderPolicy.Scratchpad(folders.Work), SpawnContract.GrantedTools).ShouldBe(ToolVerdict.OutsideFolder);
    }

    /// <summary>
    /// Infosec N4 of the second round, on real folders: a path whose links cannot all be read, or that has more
    /// links than the kernel follows, cannot be resolved, so it is outside. Before, the unread link and the links past
    /// the cap were taken as plain names inside the folder.
    /// </summary>
    [Fact]
    public void A_path_with_more_links_than_the_kernel_follows_is_outside()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links on real folders are checked on Unix only.");
        using RealFolders folders = new();
        for (int index = 0; index < 41; index++)
        {
            folders.Link("l" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), "l" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        File.WriteAllText(Path.Combine(folders.Work, "l41"), "x");

        FolderToolPolicy.Verdict("Read", FilePath("l0"), FolderPolicy.Scratchpad(folders.Work), SpawnContract.GrantedTools).ShouldBe(ToolVerdict.OutsideFolder);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_path_through_a_folder_that_cannot_be_read_is_outside()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Folder modes are checked on Unix only.");
        Assert.SkipWhen(Environment.UserName == "root", "Root reads every folder whatever its mode.");
        using RealFolders folders = new();
        string locked = Path.Combine(folders.Work, "locked");
        Directory.CreateDirectory(locked);
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            FolderToolPolicy.Verdict("Read", FilePath("locked/x"), FolderPolicy.Scratchpad(folders.Work), SpawnContract.GrantedTools).ShouldBe(ToolVerdict.OutsideFolder);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void A_dot_dot_that_stays_inside_after_its_link_is_inside()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links on real folders are checked on Unix only.");

        using RealFolders folders = new();
        Directory.CreateDirectory(Path.Combine(folders.Work, "real", "sub"));
        folders.Link("link", Path.Combine(folders.Work, "real", "sub"));

        FolderToolPolicy.Verdict("Read", FilePath("link/../notes.txt"), FolderPolicy.Scratchpad(folders.Work), SpawnContract.GrantedTools).ShouldBe(ToolVerdict.Allowed);
    }

    /// <summary>
    /// Infosec F4 and the second review: a Glob pattern is outside only when one of its expansions starts at the
    /// root or the home folder or has a <c>..</c> part. Braces are expanded to find those (bounded); what a pattern
    /// lists is checked again when the result arrives.
    /// </summary>
    [Theory]
    [InlineData("../x/*")]
    [InlineData("a/../../b")]
    [InlineData("{a,../b}/*")]
    [InlineData("{..,x}/*")]
    [InlineData("{.,.}./x")]
    [InlineData("x/{a,{b,..}}/y")]
    [InlineData("{/etc,x}/*")]
    [InlineData("{~,x}/notes")]
    [InlineData("{.../}{.../}etc")]
    [InlineData("{a,b")]
    [InlineData("@(..|x)/*")]
    [InlineData("@(x|/etc)/*")]
    [InlineData(@".\./*")]
    [InlineData(@"{x,.\.}/*")]
    [InlineData(@"{x\},..}/*")]
    [InlineData(@"\/etc/*")]
    public void A_glob_pattern_that_could_leave_the_folder_is_outside(string pattern)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() && pattern.Contains('\\', StringComparison.Ordinal), "A backslash escapes the next character on Unix only.");
        Verdict("Glob", GlobInput(pattern)).ShouldBe(ToolVerdict.OutsideFolder);
    }

    /// <summary>
    /// The third review: a pattern past <see cref="FolderToolPolicy.MostPatternCharacters"/> is not followed, so it
    /// is outside; one at the cap is checked as usual.
    /// </summary>
    [Theory]
    [InlineData(0, ToolVerdict.Allowed)]
    [InlineData(1, ToolVerdict.OutsideFolder)]
    public void A_glob_pattern_longer_than_the_cap_is_outside(int over, ToolVerdict verdict) =>
        Verdict("Glob", GlobInput(new string('a', FolderToolPolicy.MostPatternCharacters + over))).ShouldBe(verdict);

    /// <summary>The Glob input for <paramref name="pattern"/>, its backslashes escaped so the JSON reads back as written.</summary>
    private static string GlobInput(string pattern) => $$"""{"pattern":"{{pattern.Replace(@"\", @"\\", StringComparison.Ordinal)}}"}""";

    [Theory]
    [InlineData("*.txt")]
    [InlineData("**/*.md")]
    [InlineData("src/?.cs")]
    [InlineData("[ab].txt")]
    [InlineData("src/**/*.{ts,tsx}")]
    [InlineData("{a,b}.txt")]
    [InlineData("{src,test}/**/*.{cs,{xaml,json}}")]
    [InlineData("x..y/*")]
    [InlineData("v{1..3}/*")]
    [InlineData("@(a|b).txt")]
    [InlineData("x}")]
    public void An_ordinary_glob_pattern_is_allowed(string pattern) =>
        Verdict("Glob", $$"""{"pattern":"{{pattern}}"}""").ShouldBe(ToolVerdict.Allowed);

    /// <summary>A pattern whose braces expand past the bound, or open too many to follow, cannot be checked, so it is outside.</summary>
    [Theory]
    [InlineData("{a,b}", 12)]
    [InlineData("{}", 65)]
    public void A_glob_pattern_whose_braces_go_past_the_bound_is_outside(string brace, int times) =>
        Verdict("Glob", $$"""{"pattern":"{{string.Concat(Enumerable.Repeat(brace, times))}}"}""").ShouldBe(ToolVerdict.OutsideFolder);

    /// <summary>Infosec F4: a Glob or Grep listing that names a path outside the folder shows the search left it.</summary>
    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("a.txt\n/etc/hostname")]
    [InlineData("Found 2 files\na.txt\n../outside.txt")]
    [InlineData("~/notes.txt")]
    [InlineData("/etc/passwd:3")]
    public void A_listing_that_names_a_path_outside_the_folder_is_seen(string listing) =>
        FolderToolPolicy.ListsPathOutside(listing.Replace("\\n", "\n", StringComparison.Ordinal), Folder).ShouldBeTrue();

    /// <summary>Infosec N6 of the second round: a listing line no path check can read counts as outside, never an exception.</summary>
    [Fact]
    public void A_listing_line_the_check_cannot_read_is_outside() =>
        FolderToolPolicy.ListsPathOutside("a.txt\nb\0c", Folder).ShouldBeTrue();

    [Theory]
    [InlineData("a.txt")]
    [InlineData("Found 1 file\nnotes/a.txt")]
    [InlineData(Folder + "/a.txt\n" + Folder + "/b/c.txt")]
    [InlineData("a.txt:3\n\nFound 3 total occurrences across 1 file.")]
    [InlineData("No files found")]
    public void A_listing_inside_the_folder_is_not(string listing) =>
        FolderToolPolicy.ListsPathOutside(listing.Replace("\\n", "\n", StringComparison.Ordinal), Folder).ShouldBeFalse();

    [Theory]
    [InlineData("Glob", """{"pattern":"*.txt"}""", true)]
    [InlineData("Grep", """{"pattern":"x"}""", true)]
    [InlineData("Grep", """{"pattern":"x","output_mode":"files_with_matches"}""", true)]
    [InlineData("Grep", """{"pattern":"x","output_mode":"count"}""", true)]
    [InlineData("Grep", """{"pattern":"x","output_mode":"content"}""", false)]
    [InlineData("Grep", """{"pattern":"x","output_mode":"\ud83d"}""", true)]
    [InlineData("Read", """{"file_path":"a.txt"}""", false)]
    public void Only_a_result_that_is_a_list_of_paths_is_checked_as_one(string tool, string inputJson, bool checkedAsPaths) =>
        FolderToolPolicy.ListsPaths(tool, inputJson).ShouldBe(checkedAsPaths);

    /// <summary>Issue #59: an input holding half a surrogate pair, which cannot be read, is shown as it came and never throws.</summary>
    [Theory]
    [InlineData("""{"file_path":"\ud83d"}""")]
    [InlineData("""{"pattern":"\ud83d"}""")]
    [InlineData("""{"command":"\ud83d"}""")]
    public void A_target_that_cannot_be_read_is_the_input_itself(string inputJson) =>
        FolderToolPolicy.Target(inputJson, Folder).ShouldBe(inputJson);

    [Fact]
    public void A_protected_write_that_succeeded_is_a_breach_and_one_that_was_refused_is_denied()
    {
        FolderToolPolicy.IsBreach(ToolVerdict.Protected, isError: false).ShouldBeTrue();
        FolderToolPolicy.Outcome(ToolVerdict.Protected, isError: true, decision: null).ShouldBe(ToolOutcome.Denied);
    }

    /// <summary>A working folder and, beside it, a deep folder outside it, under a new temp folder.</summary>
    /// <summary>Feature 0007 (V3a-3): the thread's skills folder is read, never written, and nothing beside it is reached.</summary>
    [Fact]
    public void The_skills_folder_is_read_only_and_only_it_is_reachable_outside_the_working_folder()
    {
        using RealFolders folders = new();
        File.WriteAllText(Path.Combine(folders.Deep, "SKILL.md"), "x");
        FolderPolicy policy = FolderPolicy.Scratchpad(folders.Work) with { ReadOnly = [folders.Deep] };
        string skill = Path.Combine(folders.Deep, "SKILL.md");
        string beside = Path.Combine(Path.GetDirectoryName(folders.Deep)!, "other.md");

        FolderToolPolicy.Verdict("Read", FilePath(skill), policy, SpawnContract.GrantedTools).ShouldBe(ToolVerdict.Allowed);
        FolderToolPolicy.Verdict("Grep", $$"""{"pattern":"x","path":"{{folders.Deep}}"}""", policy, SpawnContract.GrantedTools).ShouldBe(ToolVerdict.Allowed);
        FolderToolPolicy.Verdict("Glob", $$"""{"pattern":"../**","path":"{{folders.Deep}}"}""", policy, SpawnContract.GrantedTools).ShouldBe(ToolVerdict.OutsideFolder);
        FolderToolPolicy.Verdict("Edit", FilePath(skill), policy, SpawnContract.GrantedTools).ShouldBe(ToolVerdict.OutsideFolder);
        FolderToolPolicy.Verdict("Write", FilePath(skill), policy, SpawnContract.GrantedTools).ShouldBe(ToolVerdict.OutsideFolder);
        FolderToolPolicy.Verdict("Read", FilePath(beside), policy, SpawnContract.GrantedTools).ShouldBe(ToolVerdict.OutsideFolder);
        FolderToolPolicy.Verdict("Read", FilePath(skill), FolderPolicy.Scratchpad(folders.Work), SpawnContract.GrantedTools).ShouldBe(ToolVerdict.OutsideFolder);
        FolderToolPolicy.ListingVerdict(skill + "\nnotes.md", policy, "Grep").ShouldBe(ToolVerdict.Allowed);
        FolderToolPolicy.ListingVerdict(beside, policy, "Grep").ShouldBe(ToolVerdict.OutsideFolder);
    }

    private sealed class RealFolders : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("saffron-policy-").FullName;

        public RealFolders()
        {
            Work = Path.Combine(_root, "work");
            Deep = Path.Combine(_root, "outside", "deep");
            Directory.CreateDirectory(Work);
            Directory.CreateDirectory(Deep);
            Directory.CreateDirectory(Path.Combine(Work, "inner"));
        }

        public string Work { get; }

        public string Deep { get; }

        public void Link(string name, string target) => File.CreateSymbolicLink(Path.Combine(Work, name), target);

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
