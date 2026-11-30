using System.Xml.Linq;
using Saffron.Testing;

namespace Saffron.Architecture.Tests;

/// <summary>Reads the project files themselves, so the Windows and Mac Catalyst head is covered on Linux too.</summary>
public sealed record ProjectFile(string Name, string Path, IReadOnlyList<string> ProjectReferences, IReadOnlyList<string> PackageReferences)
{
    private static readonly string[] Roots = ["src", "tools", "tests"];

    public static IReadOnlyList<ProjectFile> All { get; } = [.. Roots.SelectMany(root =>
        Directory.EnumerateFiles(RepositoryRoot.Combine(root), "*.csproj", SearchOption.AllDirectories)).Select(Load)];

    public static ProjectFile Named(string name) =>
        All.SingleOrDefault(project => project.Name == name) ?? throw new InvalidOperationException($"No project named {name}.");

    public static ProjectFile Load(string path)
    {
        XDocument document = XDocument.Load(path);
        return new ProjectFile(
            System.IO.Path.GetFileNameWithoutExtension(path),
            path,
            [.. Includes(document, "ProjectReference").Select(include => System.IO.Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))],
            [.. Includes(document, "PackageReference")]);
    }

    private static IEnumerable<string> Includes(XDocument document, string element) =>
        document.Descendants(element).Select(reference => reference.Attribute("Include")?.Value).OfType<string>();
}
