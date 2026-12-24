using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Connections;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Saffron.Yaml;

namespace Saffron.Core.Tests.Connections;

/// <summary>Projects in folders of the test's own, and what the user answered about their connections files.</summary>
internal static class ProjectsFixture
{
    public static (ProjectService Projects, ProjectConnections Files) Make(IThreadStore store, string home, FakeGitTool git, FakeFileIdentityReader? files = null)
    {
        ProjectService projects = new(
            store, new TestAppPaths(Path.Combine(home, "data")), files ?? new FakeFileIdentityReader(), git, new ThreadCatalog(), home, [], TimeProvider.System, new FakeProjectCommandDetector(), NullLogger<ProjectService>.Instance);
        return (projects, new ProjectConnections(new YamlDotNetReader(), store, projects, home, TimeProvider.System));
    }
}
