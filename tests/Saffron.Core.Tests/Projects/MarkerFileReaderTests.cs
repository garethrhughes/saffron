using Saffron.Core.Projects;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Projects;

/// <summary>
/// Feature 0034, Detection: reading a project root's marker files from disk. Only the named files, each at most 256 KiB,
/// never through a link, nothing deeper than <c>.github/workflows/</c> and the top of <c>tests/</c>.
/// </summary>
public sealed class MarkerFileReaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-markers-").FullName;
    private readonly string _outside = Directory.CreateTempSubdirectory("saffron-markers-outside-").FullName;
    private readonly FakeFileIdentityReader _files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        Directory.Delete(_outside, recursive: true);
    }

    private void Write(string relative, string text)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private Task<MarkerFiles> ReadAsync() => new MarkerFileReader(_files).ReadAsync(_root, Token);

    [Fact]
    public async Task Reads_the_marker_files_at_the_root_and_skips_the_rest()
    {
        Write("package.json", "{}");
        Write("App.slnx", "<Solution />");
        Write("README.md", "hello");
        Write("src/package.json", "{}");

        MarkerFiles markers = await ReadAsync();

        markers.Files.Select(file => file.Path).ShouldBe(["App.slnx", "package.json"]);
    }

    [Fact]
    public async Task Reads_the_content_of_a_file_detection_needs()
    {
        Write("package.json", """{ "scripts": {} }""");

        MarkerFiles markers = await ReadAsync();

        markers.Text("package.json").ShouldBe("""{ "scripts": {} }""");
    }

    [Fact]
    public async Task A_lockfile_is_known_by_name_and_size_only()
    {
        Write("package-lock.json", "{ \"lockfileVersion\": 3 }");

        MarkerFiles markers = await ReadAsync();

        markers.Files.Single().ShouldBe(new MarkerFile("package-lock.json", 24, null));
    }

    [Fact]
    public async Task Reads_ci_files_under_github_workflows_only()
    {
        Write(".github/workflows/ci.yml", "run: pnpm install");
        Write(".github/workflows/release.yaml", "x");
        Write(".github/workflows/notes.txt", "x");
        Write(".github/workflows/nested/deep.yml", "x");
        Write(".github/dependabot.yml", "x");

        MarkerFiles markers = await ReadAsync();

        markers.Workflows.Select(file => file.Path).ShouldBe([".github/workflows/ci.yml", ".github/workflows/release.yaml"]);
    }

    [Fact]
    public async Task A_symlinked_marker_file_counts_as_absent()
    {
        File.WriteAllText(Path.Combine(_outside, "package.json"), "{}");
        File.CreateSymbolicLink(Path.Combine(_root, "package.json"), Path.Combine(_outside, "package.json"));

        MarkerFiles markers = await ReadAsync();

        markers.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_symlinked_github_folder_is_not_followed()
    {
        Directory.CreateDirectory(Path.Combine(_outside, "workflows"));
        File.WriteAllText(Path.Combine(_outside, "workflows", "ci.yml"), "run: yarn install");
        Directory.CreateSymbolicLink(Path.Combine(_root, ".github"), _outside);

        MarkerFiles markers = await ReadAsync();

        markers.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_symlinked_workflows_folder_is_not_followed()
    {
        File.WriteAllText(Path.Combine(_outside, "ci.yml"), "run: yarn install");
        Directory.CreateDirectory(Path.Combine(_root, ".github"));
        Directory.CreateSymbolicLink(Path.Combine(_root, ".github", "workflows"), _outside);

        MarkerFiles markers = await ReadAsync();

        markers.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_symlinked_ci_file_counts_as_absent()
    {
        File.WriteAllText(Path.Combine(_outside, "ci.yml"), "run: yarn install");
        Directory.CreateDirectory(Path.Combine(_root, ".github", "workflows"));
        File.CreateSymbolicLink(Path.Combine(_root, ".github", "workflows", "ci.yml"), Path.Combine(_outside, "ci.yml"));

        MarkerFiles markers = await ReadAsync();

        markers.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_marker_that_is_not_a_regular_file_counts_as_absent()
    {
        Write("package.json", "{}");
        _files.NotRegular(Path.Combine(_root, "package.json"));

        MarkerFiles markers = await ReadAsync();

        markers.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_marker_folder_counts_as_absent()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Makefile"));

        MarkerFiles markers = await ReadAsync();

        markers.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_oversized_file_is_known_by_name_and_size_but_not_read()
    {
        Write("package.json", new string('x', MarkerFileReader.MaxFileBytes + 1));

        MarkerFiles markers = await ReadAsync();

        markers.Files.Single().ShouldBe(new MarkerFile("package.json", MarkerFileReader.MaxFileBytes + 1, null));
    }

    [Fact]
    public async Task A_file_at_the_bound_is_read()
    {
        Write("package.json", new string('x', MarkerFileReader.MaxFileBytes));

        MarkerFiles markers = await ReadAsync();

        markers.Text("package.json")!.Length.ShouldBe(MarkerFileReader.MaxFileBytes);
    }

    [Fact]
    public async Task Ci_files_past_the_read_limit_are_kept_by_name_without_content()
    {
        for (int i = 0; i <= MarkerFileReader.MaxFilesReadPerKind; i++)
        {
            Write($".github/workflows/ci{i:D3}.yml", "run: pnpm install");
        }

        List<MarkerFile> workflows = [.. (await ReadAsync()).Workflows];

        (workflows.Count, workflows.Count(file => file.Content is null), workflows[^1].Content).ShouldBe((MarkerFileReader.MaxFilesReadPerKind + 1, 1, null));
    }

    [Fact]
    public async Task A_root_with_more_project_files_than_the_cap_detects_no_dotnet()
    {
        Write("App.sln", "Project(\"x\") = \"App.Tests\", \"App.Tests.csproj\"");
        for (int i = 0; i <= MarkerFileReader.MaxFilesOpenedPerKind; i++)
        {
            Write($"P{i:D3}.csproj", "<Project />");
        }

        CommandDetectionResult result = CommandDetection.Detect(await ReadAsync());

        result.Line("build").ShouldBeNull();
    }

    [Fact]
    public async Task A_root_with_more_solutions_than_the_cap_detects_no_dotnet_even_with_one_project_file()
    {
        Write("App.csproj", "<Project />");
        for (int i = 0; i <= MarkerFileReader.MaxFilesOpenedPerKind; i++)
        {
            Write($"S{i:D3}.sln", "x");
        }

        CommandDetectionResult result = CommandDetection.Detect(await ReadAsync());

        result.Line("build").ShouldBeNull();
    }

    [Fact]
    public async Task A_tests_folder_over_the_listing_cap_holds_no_python_tests_and_is_named_overflowed()
    {
        Write("tests/test_a.py", "def test_x(): pass");
        for (int i = 0; i < MarkerFileReader.MaxEntriesListed; i++)
        {
            File.WriteAllBytes(Path.Combine(_root, "tests", $"f{i:D5}.txt"), []);
        }

        MarkerFiles markers = await ReadAsync();

        (markers.HasPythonTests, markers.Overflowed.Contains(MarkerKind.PythonTests)).ShouldBe((false, true));
    }

    [Fact]
    public async Task A_cancelled_read_stops_inside_the_look_at_the_python_tests()
    {
        Write("tests/test_a.py", "x");
        Write("tests/test_b.py", "x");
        _files.NotRegular(Path.Combine(_root, "tests", "test_a.py"));
        using CancellationTokenSource cancel = new();
        _files.Looking = path => { if (path.EndsWith("test_a.py", StringComparison.Ordinal)) { cancel.Cancel(); } };

        await Should.ThrowAsync<OperationCanceledException>(new MarkerFileReader(_files).ReadAsync(_root, cancel.Token));
    }

    [Fact]
    public async Task A_root_with_project_files_at_the_cap_keeps_them()
    {
        for (int i = 0; i < MarkerFileReader.MaxFilesOpenedPerKind; i++)
        {
            Write($"P{i:D3}.csproj", "<Project />");
        }

        (await ReadAsync()).Files.Count.ShouldBe(MarkerFileReader.MaxFilesOpenedPerKind);
    }

    [Fact]
    public async Task A_workflows_folder_over_the_cap_opens_at_most_the_cap()
    {
        for (int i = 0; i <= MarkerFileReader.MaxFilesOpenedPerKind; i++)
        {
            Write($".github/workflows/ci{i:D3}.yml", "run: pnpm install");
        }

        int opened = 0;
        _files.Looking = path => opened += path.EndsWith(".yml", StringComparison.Ordinal) ? 1 : 0;

        MarkerFiles markers = await ReadAsync();

        (opened <= MarkerFileReader.MaxFilesOpenedPerKind, markers.Workflows.Count()).ShouldBe((true, 0));
    }

    [Fact]
    public async Task The_fingerprint_tells_an_overflowed_kind_from_an_absent_one()
    {
        Write("App.sln", "x");
        string alone = CommandDetection.Fingerprint(await ReadAsync());
        for (int i = 0; i <= MarkerFileReader.MaxFilesOpenedPerKind; i++)
        {
            Write($"P{i:D3}.csproj", "<Project />");
        }

        CommandDetection.Fingerprint(await ReadAsync()).ShouldNotBe(alone);
    }

    [Fact]
    public async Task A_root_listing_more_entries_than_the_cap_reads_no_marker_files()
    {
        Write("package.json", "{}");
        for (int i = 0; i < MarkerFileReader.MaxEntriesListed; i++)
        {
            File.WriteAllBytes(Path.Combine(_root, $"f{i:D5}.txt"), []);
        }

        (await ReadAsync()).Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_cancelled_read_stops_inside_a_listing()
    {
        Write("README.md", "no marker here");
        using CancellationTokenSource cancel = new();
        _files.Looking = _ => cancel.Cancel();

        await Should.ThrowAsync<OperationCanceledException>(new MarkerFileReader(_files).ReadAsync(_root, cancel.Token));
    }

    [Fact]
    public async Task A_tests_folder_with_a_python_test_is_seen()
    {
        Write("tests/test_app.py", "def test_x(): pass");

        (await ReadAsync()).HasPythonTests.ShouldBeTrue();
    }

    [Fact]
    public async Task A_python_test_deeper_than_the_top_of_tests_is_not_seen()
    {
        Write("tests/unit/test_app.py", "def test_x(): pass");

        (await ReadAsync()).HasPythonTests.ShouldBeFalse();
    }

    [Fact]
    public async Task A_symlinked_tests_folder_is_not_followed()
    {
        File.WriteAllText(Path.Combine(_outside, "test_app.py"), "def test_x(): pass");
        Directory.CreateSymbolicLink(Path.Combine(_root, "tests"), _outside);

        (await ReadAsync()).HasPythonTests.ShouldBeFalse();
    }

    [Fact]
    public async Task A_symlinked_python_test_is_not_counted()
    {
        File.WriteAllText(Path.Combine(_outside, "test_app.py"), "def test_x(): pass");
        Directory.CreateDirectory(Path.Combine(_root, "tests"));
        File.CreateSymbolicLink(Path.Combine(_root, "tests", "test_app.py"), Path.Combine(_outside, "test_app.py"));

        (await ReadAsync()).HasPythonTests.ShouldBeFalse();
    }

    [Fact]
    public async Task A_missing_root_reads_as_no_marker_files()
    {
        MarkerFiles markers = await new MarkerFileReader(_files).ReadAsync(Path.Combine(_root, "gone"), Token);

        (markers.Files.Count, markers.HasPythonTests).ShouldBe((0, false));
    }

    [Fact]
    public async Task The_fingerprint_of_a_read_root_changes_when_a_file_changes()
    {
        Write("package.json", """{ "scripts": { "test": "jest" } }""");
        string before = CommandDetection.Fingerprint(await ReadAsync());
        Write("package.json", """{ "scripts": { "test": "vite" } }""");

        CommandDetection.Fingerprint(await ReadAsync()).ShouldNotBe(before);
    }

    [Fact]
    public async Task Detects_from_a_read_root()
    {
        Write("package.json", """{ "scripts": { "test": "jest" } }""");
        Write("package-lock.json", "{}");

        CommandDetectionResult result = CommandDetection.Detect(await ReadAsync());

        result.Line("check").ShouldBe("npm ci && npm test");
    }

    [Fact]
    public async Task A_file_with_invalid_utf8_does_not_throw()
    {
        await File.WriteAllBytesAsync(Path.Combine(_root, "package.json"), [0xFF, 0xFE, 0x00], Token);

        CommandDetectionResult result = CommandDetection.Detect(await ReadAsync());

        result.Line("install").ShouldBe("npm install --no-package-lock");
    }
}
