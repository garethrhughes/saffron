using Saffron.Core.Projects;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Projects;

/// <summary>Feature 0051, AC-26 and AC-27: a command that seems not to have started for want of a tool's version, and the version the repository names.</summary>
public sealed class MissingToolTests
{
    [Theory]
    [InlineData("npm test", 126, "No version is set for command npm\nConsider adding one of the following versions in your config file at /work/.tool-versions\nnodejs 20.1.0\nnodejs 22.1.0\n", "npm", "NoVersionSet")]
    [InlineData("npm run lint && npm test", 126, "No version is set for command npm\n", "npm", "NoVersionSet")]
    [InlineData("cd web && CI=1 npm test", 126, "No version is set for command npm\n", "npm", "NoVersionSet")]
    [InlineData("npm test", 126, "version 22.1.0 is not installed for nodejs\n", "npm", "NotInstalled")]
    [InlineData("ruff check . && python -m pytest", 127, "pyenv: version `3.12.1' is not installed (set by /work/.python-version)\n", "ruff", "NotInstalled")]
    [InlineData("bundle exec rspec", 127, "rbenv: version `3.3.0' is not installed (set by RBENV_VERSION)\n", "bundle", "NotInstalled")]
    [InlineData("node build.js", 127, "N/A: version \"v22\" is not yet installed.\n", "node", "NotInstalled")]
    [InlineData("go test ./...", 127, "bash: line 1: go: command not found\n", "go", "NotFound")]
    [InlineData("./node_modules/.bin/vitest run", 127, "vitest: command not found\n", "vitest", "NotFound")]
    public void The_program_that_seems_not_to_have_started_is_named_from_the_line(string line, int code, string output, string program, string form) =>
        MissingTool.ProgramOf(line, code, output).ShouldBe(new NotStartedProgram(program, Enum.Parse<NotStartedForm>(form)));

    [Theory]
    [InlineData("npm test", 1, "No version is set for command npm\n")]
    [InlineData("npm test", 0, "No version is set for command npm\n")]
    [InlineData("npm test", 137, "No version is set for command npm\n")]
    [InlineData("npm test", null, "No version is set for command npm\n")]
    [InlineData("npm test", 127, "sh: eslint: command not found\n")]
    [InlineData("npm test", 126, "No version is set for command node-gyp\n")]
    [InlineData("npm test", 126, "Permission denied\n")]
    [InlineData("npm test", 126, "")]
    [InlineData("make check", 127, "pyenv: version `3.12.1' is not installed\n")]
    [InlineData("echo $(npm test)", 126, "No version is set for command npm\n")]
    [InlineData("npm\u202Ex test", 127, "npm\u202Ex: command not found\n")]
    public void Any_other_end_says_nothing(string line, int? code, string output) =>
        MissingTool.ProgramOf(line, code, output).ShouldBeNull();

    [Fact]
    public void Only_the_output_s_last_lines_are_read()
    {
        string later = string.Concat(Enumerable.Repeat("a line\n", MissingTool.MostLines));

        MissingTool.ProgramOf("npm test", 126, "No version is set for command npm\n" + later).ShouldBeNull();
        MissingTool.ProgramOf("npm test", 126, later + "No version is set for command npm\n").ShouldBe(new NotStartedProgram("npm", NotStartedForm.NoVersionSet));
    }

    /// <summary>Infosec M-2: what the output says, and only the first asks for a file, since the others name a version already or none.</summary>
    [Theory]
    [InlineData("NoVersionSet", "npm may not have started: its output says no version of it is set.", " Add a .tool-versions file that says which one to use.")]
    [InlineData("NotInstalled", "npm may not have started: its output says the version it needs is not installed.", "")]
    [InlineData("NotFound", "npm may not have started: its output says the command was not found.", "")]
    public void The_note_says_what_the_output_says(string form, string first, string last)
    {
        NotStartedProgram npm = new("npm", Enum.Parse<NotStartedForm>(form));

        MissingTool.Note(npm, []).ShouldBe(first);
        MissingTool.Note(npm, [new("Node", "22", "ci.yml")]).ShouldBe(first + " This project names Node 22 in ci.yml." + last);
        MissingTool.Note(npm, [new("Node", "20.1", ".nvmrc"), new("Node", "22", "a CI file")]).ShouldBe(first + " This project names Node 20.1 in .nvmrc and Node 22 in a CI file." + last);
        MissingTool.Note(npm, [new("Node", "22", ".tool-versions")], hasToolVersions: true).ShouldBe(first + " This project names Node 22 in .tool-versions.");
    }
}
