using System.Xml.Linq;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Guard 3 (proposal 0001, section 3): the reference graph is one way, <c>UI -> Contracts &lt;- Core &lt;- adapters</c>,
/// and only the two heads see everything.
/// </summary>
public sealed class ReferenceGraphTests
{
    /// <summary>Every production project and exactly what it may reference. A new project must be added here.</summary>
    private static readonly Dictionary<string, string[]> AllowedProjectReferences = new()
    {
        ["Saffron.Contracts"] = [],
        ["Saffron.Core"] = ["Saffron.Contracts", "Saffron.Bridge.Protocol"],
        ["Saffron.Bridge.Protocol"] = [],
        ["Saffron.Bridge"] = ["Saffron.Bridge.Protocol"],
        ["Saffron.Storage.Sqlite"] = ["Saffron.Core"],
        ["Saffron.Yaml"] = ["Saffron.Core"],
        ["Saffron.Providers.ClaudeCode"] = ["Saffron.Core"],
        ["Saffron.Sandbox"] = ["Saffron.Core"],
        ["Saffron.Git"] = ["Saffron.Core"],
        ["Saffron.Hosts.GitHub"] = ["Saffron.Core"],
        ["Saffron.Mcp"] = ["Saffron.Core"],
        ["Saffron.Terminal"] = ["Saffron.Core"],
        ["Saffron.Platform"] = ["Saffron.Core"],
        ["Saffron.Platform.Linux"] = ["Saffron.Core"],
        ["Saffron.UI"] = ["Saffron.Contracts"],
        // Feature 0036: the Linux head composes the GitHub pull request host. src/Saffron.App does not yet (its lockfiles restore only on Windows and macOS).
        ["Saffron.App.Linux"] = ["Saffron.Contracts", "Saffron.Core", "Saffron.Storage.Sqlite", "Saffron.Yaml", "Saffron.Providers.ClaudeCode", "Saffron.Git", "Saffron.Hosts.GitHub", "Saffron.Mcp", "Saffron.Terminal", "Saffron.Platform", "Saffron.Platform.Linux", "Saffron.Sandbox", "Saffron.UI"],
        ["Saffron.App"] = ["Saffron.Contracts", "Saffron.Core", "Saffron.Storage.Sqlite", "Saffron.Yaml", "Saffron.Providers.ClaudeCode", "Saffron.Git", "Saffron.Platform", "Saffron.UI"],
        ["Saffron.Tokens.Generator"] = [],
        ["Saffron.Fidelity.Compare"] = [],
    };

    private const string FakesProject = "Saffron.Contracts.Fakes";

    private static readonly string[] UiPackages = ["CommunityToolkit.Mvvm", "Microsoft.CodeAnalysis.BannedApiAnalyzers", "Microsoft.Maui.Controls"];

    private static IEnumerable<ProjectFile> Production => ProjectFile.All.Where(project => !project.Path.Contains("/tests/", StringComparison.Ordinal) && !project.Path.Contains("\\tests\\", StringComparison.Ordinal));

    public static TheoryData<string> ProductionProjects => [.. AllowedProjectReferences.Keys];

    [Fact]
    public void Every_production_project_is_listed_here_and_every_listed_project_exists()
    {
        Production.Select(project => project.Name).Order(StringComparer.Ordinal)
            .ShouldBe(AllowedProjectReferences.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(ProductionProjects))]
    public void A_project_references_only_the_projects_it_is_allowed(string name)
    {
        ProjectFile.Named(name).ProjectReferences.Order(StringComparer.Ordinal)
            .ShouldBe(AllowedProjectReferences[name].Order(StringComparer.Ordinal), name);
    }

    [Fact]
    public void Saffron_UI_references_Saffron_Contracts_and_nothing_else()
    {
        ProjectFile.Named("Saffron.UI").ProjectReferences.ShouldBe(["Saffron.Contracts"]);
    }

    [Fact]
    public void Saffron_UI_uses_only_maui_the_mvvm_toolkit_and_the_banned_api_analyzer()
    {
        ProjectFile.Named("Saffron.UI").PackageReferences.Order(StringComparer.Ordinal).ShouldBe(UiPackages);
    }

    [Fact]
    public void Contracts_and_the_tools_use_no_package_at_all()
    {
        foreach (string name in (string[])["Saffron.Contracts", "Saffron.Core", "Saffron.Bridge.Protocol", "Saffron.Bridge", "Saffron.Providers.ClaudeCode", "Saffron.Git", "Saffron.Tokens.Generator", "Saffron.Fidelity.Compare"])
        {
            ProjectFile.Named(name).PackageReferences.ShouldBeEmpty(name);
        }
    }

    [Fact]
    public void The_store_uses_the_sqlite_package_and_nothing_else()
    {
        ProjectFile.Named("Saffron.Storage.Sqlite").PackageReferences.ShouldBe(["Microsoft.Data.Sqlite"]);
    }

    /// <summary>Feature 0007, V3a-4: YAML is read in its own project, so Core keeps no package.</summary>
    [Fact]
    public void The_yaml_reader_uses_the_yamldotnet_package_and_nothing_else()
    {
        ProjectFile.Named("Saffron.Yaml").PackageReferences.ShouldBe(["YamlDotNet"]);
    }

    /// <summary>Feature 0036, AC-4 and AC-16: the GitHub adapter's one package is its HTTP client factory, and Core never reaches it.</summary>
    [Fact]
    public void The_github_host_uses_the_http_client_factory_and_nothing_else()
    {
        ProjectFile.Named("Saffron.Hosts.GitHub").PackageReferences.ShouldBe(["Microsoft.Extensions.Http"]);
        Reachable("Saffron.Core").ShouldNotContain("Saffron.Hosts.GitHub");
    }

    /// <summary>Feature 0039: the MCP client is in its own project, on the heads that compose it, so Core and the UI never reach it.</summary>
    [Fact]
    public void The_connections_use_the_mcp_client_and_nothing_else()
    {
        ProjectFile.Named("Saffron.Mcp").PackageReferences.ShouldBe(["ModelContextProtocol.Core"]);
        Production.Where(project => Reachable(project.Name).Contains("Saffron.Mcp")).Select(project => project.Name).ShouldBe(["Saffron.App.Linux"]);
    }

    /// <summary>Feature 0045, AC-6: the terminal engine is in its own project, on the head that composes it, so Core and the UI never reach it.</summary>
    [Fact]
    public void The_terminal_uses_its_engine_and_nothing_else()
    {
        ProjectFile.Named("Saffron.Terminal").PackageReferences.ShouldBe(["XTerm.NET"]);
        Production.Where(project => Reachable(project.Name).Contains("Saffron.Terminal")).Select(project => project.Name).ShouldBe(["Saffron.App.Linux"]);
    }

    [Fact]
    public void Only_the_store_and_what_is_built_on_it_can_reach_sqlite()
    {
        string[] reachers = [.. Production.Where(project => project.Name == "Saffron.Storage.Sqlite" || Reachable(project.Name).Contains("Saffron.Storage.Sqlite"))
            .Select(project => project.Name).Order(StringComparer.Ordinal)];

        reachers.ShouldBe(["Saffron.App", "Saffron.App.Linux", "Saffron.Storage.Sqlite"]);
    }

    /// <summary>The fakes' source is compiled into the Linux head for its fixtures, so it can use only what the UI can.</summary>
    [Fact]
    public void The_contract_fakes_reference_Saffron_Contracts_and_no_package()
    {
        ProjectFile fakes = ProjectFile.Named(FakesProject);

        fakes.ProjectReferences.ShouldBe(["Saffron.Contracts"]);
        fakes.PackageReferences.ShouldBeEmpty();
    }

    [Fact]
    public void The_Linux_head_compiles_the_fakes_only_when_it_has_the_fidelity_hooks()
    {
        XElement[] links = [.. XDocument.Load(ProjectFile.Named("Saffron.App.Linux").Path).Descendants("Compile")
            .Where(compile => compile.Attribute("Include")?.Value.Contains(FakesProject, StringComparison.Ordinal) == true)];

        links.Length.ShouldBe(1);
        string? condition = links[0].Parent!.Attribute("Condition")?.Value;
        condition.ShouldBe("'$(SaffronFidelityHooks)' == 'true'");
    }

    /// <summary>The fixtures among them compose the engine with a provider that runs a script: a build people are given must hold none of it.</summary>
    [Fact]
    public void The_Linux_head_compiles_its_fixtures_only_when_it_has_the_fidelity_hooks()
    {
        XElement[] removals = [.. XDocument.Load(ProjectFile.Named("Saffron.App.Linux").Path).Descendants("Compile")
            .Where(compile => compile.Attribute("Remove")?.Value == @"Fidelity\**")];

        removals.ShouldHaveSingleItem().Parent!.Attribute("Condition")?.Value.ShouldBe("'$(SaffronFidelityHooks)' != 'true'");
    }

    [Fact]
    public void The_windows_and_mac_head_never_compiles_the_fakes()
    {
        File.ReadAllText(ProjectFile.Named("Saffron.App").Path).ShouldNotContain(FakesProject);
    }

    [Fact]
    public void No_project_but_a_head_references_Saffron_UI()
    {
        string[] referrers = [.. Production.Where(project => project.ProjectReferences.Contains("Saffron.UI")).Select(project => project.Name).Order(StringComparer.Ordinal)];

        referrers.ShouldBe(["Saffron.App", "Saffron.App.Linux"]);
    }

    [Fact]
    public void Gtk_packages_stay_out_of_everything_the_windows_and_mac_head_builds()
    {
        HashSet<string> reachable = Reachable("Saffron.App");

        foreach (string name in reachable)
        {
            ProjectFile.Named(name).PackageReferences.ShouldNotContain(package => package.Contains("Gtk4", StringComparison.Ordinal), name);
        }

        reachable.ShouldNotContain("Saffron.Platform.Linux");
    }

    [Fact]
    public void The_graph_has_no_cycle()
    {
        foreach (string name in AllowedProjectReferences.Keys)
        {
            Reachable(name).ShouldNotContain(name);
        }
    }

    [Fact]
    public void Saffron_UI_bans_the_apis_the_plan_lists()
    {
        string banned = File.ReadAllText(Path.Combine(Path.GetDirectoryName(ProjectFile.Named("Saffron.UI").Path)!, "BannedSymbols.txt"));

        foreach (string symbol in (string[])["T:System.IO.File;", "T:System.IO.Directory;", "T:System.Diagnostics.Process;", "T:System.Net.Http.HttpClient;", "N:System.Net.Sockets;", "N:Microsoft.Data.Sqlite;", "M:Microsoft.Maui.Graphics.Color.FromArgb(System.String);", "T:Microsoft.Maui.Graphics.Colors;"])
        {
            banned.ShouldContain(symbol);
        }
    }

    /// <summary>Every project reachable from <paramref name="name"/> by project references, not counting itself unless there is a cycle.</summary>
    private static HashSet<string> Reachable(string name)
    {
        HashSet<string> seen = [];
        Stack<string> pending = new(ProjectFile.Named(name).ProjectReferences);
        while (pending.TryPop(out string? next))
        {
            if (seen.Add(next))
            {
                foreach (string reference in ProjectFile.Named(next).ProjectReferences)
                {
                    pending.Push(reference);
                }
            }
        }

        return seen;
    }
}
