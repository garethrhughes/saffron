using Saffron.Core.Projects;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Projects;

/// <summary>Feature 0051, AC-27 and AC-29: the version a repository names for a tool, read by the marker reader's rules; nothing else of a file is ever given.</summary>
public sealed class ToolVersionFinderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-versions-").FullName;
    private readonly string _outside = Directory.CreateTempSubdirectory("saffron-versions-outside-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        Directory.Delete(_outside, recursive: true);
    }

    [Theory]
    [InlineData("npm", ".nvmrc", "v22\n", "Node 22 .nvmrc")]
    [InlineData("node", ".node-version", "22.1.0", "Node 22.1.0 .node-version")]
    [InlineData("pytest", ".python-version", "# ours\n3.12\n", "Python 3.12 .python-version")]
    [InlineData("npx", ".tool-versions", "python 3.12.1\nnodejs 20.1.0 # for the site\n", "Node 20.1.0 .tool-versions")]
    [InlineData("go", ".tool-versions", "golang 1.24.2\n", "Go 1.24.2 .tool-versions")]
    [InlineData("npm", "package.json", """{ "engines": { "node": "20" } }""", "Node 20 package.json")]
    [InlineData("npm", ".github/workflows/ci.yml", "jobs:\n  test:\n    steps:\n      - uses: actions/setup-node@v4\n        with:\n          node-version: '22' # LTS\n", "Node 22 ci.yml")]
    [InlineData("npm", ".github/workflows/ci.yml", "    - name: Node\n      uses: \"actions/setup-node@v4\"\n      with:\n        cache: npm\n        node-version: v22.1\n", "Node 22.1 ci.yml")]
    public void A_plain_version_is_named_with_its_file(string program, string file, string text, string expected)
    {
        Write(file, text);

        Found(program).ShouldBe([expected]);
    }

    [Theory]
    [InlineData(".nvmrc", "lts/iron")]
    [InlineData(".nvmrc", "22 && rm -rf /")]
    [InlineData(".nvmrc", "22.1.0.4")]
    [InlineData(".nvmrc", "12345")]
    [InlineData(".nvmrc", "\u0662\u0662")]
    [InlineData(".nvmrc", "20\n22\n")]
    [InlineData("package.json", """{ "engines": { "node": ">=20" } }""")]
    [InlineData("package.json", """{ "engines": "20" """)]
    [InlineData("package.json", """{ "engines": { "node": "\ud800" } }""")]
    [InlineData(".tool-versions", "nodejs system\nnodejs-extra 20\n")]
    [InlineData(".github/workflows/ci.yml", "      - uses: actions/setup-node@v4\n        with:\n          node-version: ${{ matrix.node }}\n")]
    [InlineData(".github/workflows/ci.yml", "      - uses: actions/setup-node@v4\n      - uses: other/thing@v1\n        with:\n          node-version: 22\n")]
    [InlineData(".github/workflows/ci.yml", "      - uses: actions/setup-node@v4\n      - run: echo\n        with:\n          node-version: 22\n")]
    public void Anything_else_is_not_said(string file, string text)
    {
        Write(file, text);

        Found("npm").ShouldBeEmpty();
    }

    [Fact]
    public void Two_that_differ_are_both_named_and_the_same_one_once()
    {
        Write(".nvmrc", "20");
        Write("package.json", """{ "engines": { "node": "20" } }""");
        Write(".github/workflows/ci.yml", "- uses: actions/setup-node@v4\n  with:\n    node-version: 22\n");

        Found("npm").ShouldBe(["Node 20 .nvmrc", "Node 22 ci.yml"]);
    }

    [Theory]
    [InlineData("a b.yml")]
    [InlineData("-x.yml")]
    [InlineData("ci\u202E.yml")]
    [InlineData("ci\n22.yml")]
    public void A_ci_file_with_another_name_is_only_a_ci_file(string name)
    {
        Write(".github/workflows/" + name, "- uses: actions/setup-node@v4\n  with:\n    node-version: 22\n");

        Found("npm").ShouldBe(["Node 22 a CI file"]);
    }

    [Fact]
    public void The_folder_the_command_ran_in_is_read_first_and_the_project_s_when_it_names_none()
    {
        Write("web/.nvmrc", "18");
        Write(".nvmrc", "22");

        Found("npm", "web").ShouldBe(["Node 18 .nvmrc"]);
        Found("npm", "api").ShouldBe(["Node 22 .nvmrc"]);
        Found("npm").ShouldBe(["Node 22 .nvmrc"]);
    }

    [Fact]
    public void A_link_is_never_followed_and_no_more_than_64_files_are_read()
    {
        File.WriteAllText(Path.Combine(_outside, ".nvmrc"), "18");
        File.CreateSymbolicLink(Path.Combine(_root, ".nvmrc"), Path.Combine(_outside, ".nvmrc"));
        Found("npm").ShouldBeEmpty();

        for (int file = 0; file < ToolVersionFinder.MostFilesRead; file++)
        {
            Write($".github/workflows/a{file:000}.yml", "on: push\n");
        }

        Write(".github/workflows/z.yml", "- uses: actions/setup-node@v4\n  with:\n    node-version: 22\n");
        Found("npm").ShouldBeEmpty();
    }

    [Fact]
    public void A_program_of_no_known_tool_has_no_version()
    {
        Write(".nvmrc", "22");

        Found("make").ShouldBeEmpty();
    }

    private IEnumerable<string> Found(string program, string folder = "") =>
        new ToolVersionFinder(new FakeFileIdentityReader()).Find(_root, folder, program, Token).Versions.Select(named => $"{named.Tool} {named.Version} {named.File}");

    private void Write(string relative, string text)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
