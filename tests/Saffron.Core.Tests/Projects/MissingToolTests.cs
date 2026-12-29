using Saffron.Core.Projects;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Projects;

/// <summary>Feature 0051, AC-26 and AC-27: a command that seems not to have started for want of a tool's version, and the version the repository names.</summary>
public sealed class MissingToolTests
{
    [Theory]
    [InlineData("npm test", 126, "No version is set for command npm\nConsider adding one of the following versions in your config file at /work/.tool-versions\nnodejs 20.1.0\nnodejs 22.1.0\n", "npm")]
    [InlineData("npm run lint && npm test", 126, "No version is set for command npm\n", "npm")]
    [InlineData("cd web && CI=1 npm test", 126, "No version is set for command npm\n", "npm")]
    [InlineData("npm test", 126, "version 22.1.0 is not installed for nodejs\n", "npm")]
    [InlineData("ruff check . && python -m pytest", 127, "pyenv: version `3.12.1' is not installed (set by /work/.python-version)\n", "ruff")]
    [InlineData("bundle exec rspec", 127, "rbenv: version `3.3.0' is not installed (set by RBENV_VERSION)\n", "bundle")]
    [InlineData("node build.js", 127, "N/A: version \"v22\" is not yet installed.\n", "node")]
    [InlineData("go test ./...", 127, "bash: line 1: go: command not found\n", "go")]
    [InlineData("./node_modules/.bin/vitest run", 127, "vitest: command not found\n", "vitest")]
    public void The_program_that_seems_not_to_have_started_is_named_from_the_line(string line, int code, string output, string program) =>
        MissingTool.ProgramOf(line, code, output).ShouldBe(program);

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
        MissingTool.ProgramOf("npm test", 126, later + "No version is set for command npm\n").ShouldBe("npm");
    }

    [Fact]
    public void The_note_is_the_brief_s_words()
    {
        MissingTool.Note("npm", []).ShouldBe("npm may not have started: its output says no version of it is set.");
        MissingTool.Note("npm", [new("Node", "22", "ci.yml")]).ShouldBe(
            "npm may not have started: its output says no version of it is set. This project names Node 22 in ci.yml. Add a .tool-versions file that says which one to use.");
        MissingTool.Note("npm", [new("Node", "20.1", ".nvmrc"), new("Node", "22", "a CI file")]).ShouldBe(
            "npm may not have started: its output says no version of it is set. This project names Node 20.1 in .nvmrc and Node 22 in a CI file. Add a .tool-versions file that says which one to use.");
    }

    [Fact]
    public void A_project_that_has_the_file_already_is_not_told_to_add_it() =>
        MissingTool.Note("npm", [new("Node", "22", ".tool-versions")], hasToolVersions: true).ShouldBe(
            "npm may not have started: its output says no version of it is set. This project names Node 22 in .tool-versions.");

    [Fact]
    public void The_note_is_found_again_in_a_step_s_summary()
    {
        string note = MissingTool.Note("npm", [new("Node", "22", "ci.yml")]);

        MissingTool.NoteIn("Exited 126 after 3 s. " + note).ShouldBe(note);
        MissingTool.NoteIn("Exited 126.").ShouldBeNull();
        MissingTool.NoteIn("Timed out after 600 s.").ShouldBeNull();
    }
}
