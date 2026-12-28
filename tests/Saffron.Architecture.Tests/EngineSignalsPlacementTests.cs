using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0014 (infosec L-1): the engine's test signals are public, so that the test projects can set them. This keeps
/// compiled references to them out of the heads and every other <c>src/</c> assembly: no project but <c>Saffron.Core</c>,
/// which raises them, names <c>EngineSignals</c> or touches a <c>Signals</c> property, in its source or in what it
/// compiles to (a target-typed <c>new()</c> names no type in the source, but its assembly references one). Reflection by
/// a string is not caught: nothing static can see it.
/// </summary>
public sealed partial class EngineSignalsPlacementTests
{
    private const string CoreProject = "Saffron.Core";

    [GeneratedRegex(@"\bEngineSignals\b|\bSignals\s*=(?!=)|\.Signals\b")]
    private static partial Regex SignalsWord();

    [Fact]
    public void No_project_but_Saffron_Core_names_the_engine_signals()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != CoreProject))
        {
            foreach (string file in SourceFiles(project))
            {
                string[] lines = File.ReadAllLines(file);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (SignalsWord().IsMatch(lines[index]))
                    {
                        found.Add($"{Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/')}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        found.ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: the same search finds them where they are made and passed on.</summary>
    [Fact]
    public void The_search_finds_them_in_Saffron_Core_itself()
    {
        string core = string.Concat(SourceFiles(RepositoryRoot.Combine("src", CoreProject)).Select(File.ReadAllText));

        foreach (string written in (string[])["public sealed class EngineSignals", "Signals = options.Signals", "options.Signals"])
        {
            SignalsWord().IsMatch(written).ShouldBeTrue(written);
            core.ShouldContain(written, Case.Sensitive);
        }
    }

    private const string SignalsType = "EngineSignals";
    private const string SignalsNamespace = "Saffron.Core.Hosting";

    /// <summary>What a compiled <c>src/</c> assembly holds: no reference to the signals type, its members or a Signals property.</summary>
    [Fact]
    public void No_built_assembly_but_Saffron_Core_references_the_engine_signals()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != CoreProject))
        {
            foreach (string assembly in BuiltAssemblies(project))
            {
                found.AddRange(SignalsReferences(assembly).Select(reference => $"{Path.GetRelativePath(RepositoryRoot.Path, assembly).Replace('\\', '/')}: {reference}"));
            }
        }

        found.ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: every <c>src/</c> project but Core was read, built, and the same reading finds the references a test assembly makes.</summary>
    [Fact]
    public void Every_built_assembly_is_read_and_the_reading_finds_the_references_in_the_engine_tests()
    {
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != CoreProject))
        {
            BuiltAssemblies(project).ShouldNotBeEmpty(project);
        }

        string engineTests = RepositoryRoot.Combine("tests", "Saffron.Engine.Tests", "bin", Configuration, "net11.0", "Saffron.Engine.Tests.dll");
        string[] references = SignalsReferences(engineTests);
        references.ShouldContain($"type {SignalsNamespace}.{SignalsType}");
        references.ShouldContain("member EngineOptions.set_Signals");
        references.ShouldContain($"member {SignalsType}.set_TurnEndAwaited");
    }

    private static string Configuration => new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;

    /// <summary>The project's own assembly, as built for each target and runtime under its <c>bin</c> folder.</summary>
    internal static string[] BuiltAssemblies(string project)
    {
        string projectFile = Directory.GetFiles(project, "*.csproj").Single();
        Match named = Regex.Match(File.ReadAllText(projectFile), "<AssemblyName>([^<$]+)</AssemblyName>");
        string name = named.Success ? named.Groups[1].Value : Path.GetFileNameWithoutExtension(projectFile);
        string bin = Path.Combine(project, "bin", Configuration);
        return Directory.Exists(bin) ? Directory.GetFiles(bin, name + ".dll", SearchOption.AllDirectories) : [];
    }

    /// <summary>Every reference in an assembly's metadata to the signals type, to a member of it, or to a Signals property's accessor.</summary>
    private static string[] SignalsReferences(string assembly)
    {
        using FileStream stream = File.OpenRead(assembly);
        using PEReader pe = new(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        List<string> found = [];
        foreach (TypeReferenceHandle handle in metadata.TypeReferences)
        {
            TypeReference type = metadata.GetTypeReference(handle);
            if (metadata.GetString(type.Name) == SignalsType && metadata.GetString(type.Namespace) == SignalsNamespace)
            {
                found.Add($"type {SignalsNamespace}.{SignalsType}");
            }
        }

        foreach (MemberReferenceHandle handle in metadata.MemberReferences)
        {
            MemberReference member = metadata.GetMemberReference(handle);
            string name = metadata.GetString(member.Name);
            string owner = member.Parent.Kind == HandleKind.TypeReference ? metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Name) : string.Empty;
            if (owner == SignalsType || name is "get_Signals" or "set_Signals")
            {
                found.Add($"member {owner}.{name}");
            }
        }

        return [.. found];
    }

    private static IEnumerable<string> SourceFiles(string project) =>
        Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
