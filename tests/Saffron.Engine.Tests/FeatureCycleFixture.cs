using Saffron.Core.Workflows;
using Saffron.Yaml;

namespace Saffron.Engine.Tests;

/// <summary>
/// ADR 0071, point 3: the tests' own Feature cycle, the workflow and four agents Saffron shipped until then, copied beside the
/// tests as <c>feature-cycle/</c>. Its developer and reviewer are Saffron's own shipped ones.
/// </summary>
internal static class FeatureCycleFixture
{
    /// <summary>The fixture's folder in the build output: <c>agents/</c> and <c>workflows/</c>, as a definitions root lays them out.</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "feature-cycle");

    /// <summary>The four agents Feature cycle adds to Saffron's developer and reviewer.</summary>
    public static readonly string[] Agents = ["architect", "decision-log", "feature-intake", "infosec"];

    /// <summary>Copies the workflow and its four agents into the definitions root <paramref name="root"/> (a home or project <c>.saffron</c>).</summary>
    public static void CopyInto(string root)
    {
        foreach (string file in Directory.GetFiles(Folder, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(root, Path.GetRelativePath(Folder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    /// <summary>The fixture's text of <c>workflows/feature-cycle.yml</c>.</summary>
    public static string WorkflowText => File.ReadAllText(Path.Combine(Folder, "workflows", "feature-cycle.yml"));

    /// <summary>The fixture's Feature cycle, parsed.</summary>
    public static WorkflowDefinition Workflow() => WorkflowParser.Parse(new YamlDotNetReader(), "feature-cycle.yml", WorkflowText);

    /// <summary>The path of the fixture's agent <paramref name="name"/>.</summary>
    public static string AgentPath(string name) => Path.Combine(Folder, "agents", name + ".md");
}
