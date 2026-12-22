using System.Diagnostics;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Linux.Files;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>The reads of definition files against what a command can change meanwhile (the review of feature 0038), with the real opener.</summary>
public sealed class DefinitionReadTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-definition-read-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private DefinitionRoot Root => new(DefinitionRootKind.Project, Path.Combine(_folder, ".saffron"));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A pipe put in a file's place after every look: an ordinary open would wait for a writer for good, holding the thread's start or its check.</summary>
    [Fact]
    public async Task A_pipe_swapped_in_as_the_file_is_opened_is_refused_and_never_waited_for()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "mkfifo is Linux here.");
        string file = Write("agents/helper.md", "---\nname: helper\ndescription: d\n---\nBody\n");
        FileOpening SwapsForAPipe(string root, string relative)
        {
            File.Delete(file);
            Pipe(file);
            return OperatingSystem.IsLinux() ? new StatxFileIdentityReader().OpenRegularFile(root, relative) : throw new PlatformNotSupportedException();
        }

        DefinitionStore store = new(new YamlDotNetReader(), SwapsForAPipe);

        try
        {
            AgentLoad load = await Task.Run(() => store.LoadAgentAsync([Root], "helper", Token), Token).WaitAsync(TimeSpan.FromSeconds(20), Token);

            load.Problem!.Reason.ShouldBe("The file is not a regular file.");
        }
        finally
        {
            // Lets go of an open that did wait.
            using FileStream writer = new(file, FileMode.Open, FileAccess.ReadWrite);
        }
    }

    [Fact]
    public async Task A_skill_of_more_folders_than_the_limit_is_refused()
    {
        Write("skills/notes/SKILL.md", "---\nname: notes\ndescription: d\n---\nBody\n");
        for (int index = 0; index <= DefinitionStore.MaxSkillFolders; index++)
        {
            Directory.CreateDirectory(Path.Combine(Root.Path, "skills", "notes", "f" + index));
        }

        DefinitionStore store = new(new YamlDotNetReader());

        (await store.SkillProblemAsync(Root, "notes", Token)).ShouldNotBeNull().ShouldContain($"The skill has more than {DefinitionStore.MaxSkillFolders} folders.");
    }

    [Fact]
    public async Task A_walk_of_a_skills_folders_ends_when_it_is_stopped()
    {
        Write("skills/notes/one/a.md", "a");
        using CancellationTokenSource stopped = new();
        await stopped.CancelAsync();

        // No file is read before the walk ends, so only the walk itself can see the stop: a link in the way would be found after it.
        File.CreateSymbolicLink(Path.Combine(Root.Path, "skills", "notes", "one", "link"), "/nowhere");
        await Should.ThrowAsync<OperationCanceledException>(() => DefinitionStore.ReadSkillFilesAsync(Path.Combine(Root.Path, "skills", "notes"), stopped.Token));
    }

    private static void Pipe(string path)
    {
        using Process made = Process.Start("mkfifo", [path]);
        made.WaitForExit();
        made.ExitCode.ShouldBe(0);
    }

    private string Write(string path, string text)
    {
        string file = Path.Combine(Root.Path, path);
        WorkflowFiles.Write(file, text);
        return file;
    }
}
