using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// The same rule read from the compiled assemblies, which is what actually ships: a type in Saffron.UI can
/// only depend on what Saffron.UI.dll references. Reads metadata only; nothing is loaded or run.
/// </summary>
public sealed class CompiledReferenceTests
{
    private static readonly string[] UiMayReference = ["CommunityToolkit.Mvvm", "Microsoft.Maui", "Microsoft.Maui.Controls", "Microsoft.Maui.Controls.Xaml", "Microsoft.Maui.Graphics", "Microsoft.Maui.Essentials", "Saffron.Contracts"];

    [Fact]
    public void Saffron_UI_dll_references_only_the_framework_maui_the_mvvm_toolkit_and_contracts()
    {
        string[] outside = [.. References("Saffron.UI").Where(name => !IsFramework(name) && !UiMayReference.Contains(name))];

        outside.ShouldBeEmpty();
        References("Saffron.UI").ShouldContain("Saffron.Contracts");
    }

    [Fact]
    public void Saffron_Contracts_dll_references_only_the_framework()
    {
        References("Saffron.Contracts").Where(name => !IsFramework(name)).ShouldBeEmpty();
    }

    [Fact]
    public void Saffron_Core_dll_references_only_the_framework_contracts_and_the_bridge_frames()
    {
        References("Saffron.Core").Where(name => !IsFramework(name)).ShouldBeSubsetOf(["Saffron.Contracts", "Saffron.Bridge.Protocol"]);
    }

    /// <summary>The bridge's frames are shared by the AOT bridge and the hub; they may use the framework only (feature 0003, section 2.1).</summary>
    [Fact]
    public void Saffron_Bridge_Protocol_dll_references_only_the_framework()
    {
        References("Saffron.Bridge.Protocol").Where(name => !IsFramework(name)).ShouldBeEmpty();
    }

    [Fact]
    public void Neither_platform_assembly_references_the_ui()
    {
        References("Saffron.Platform").ShouldNotContain("Saffron.UI");
    }

    private static bool IsFramework(string name) =>
        name is "netstandard" or "mscorlib" || name.StartsWith("System.", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) || name == "System";

    /// <summary>The assembly names <paramref name="project"/>'s built dll references.</summary>
    private static string[] References(string project)
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string path = RepositoryRoot.Combine("src", project, "bin", configuration, "net11.0", project + ".dll");
        using FileStream stream = File.OpenRead(path);
        using PEReader pe = new(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        return [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))];
    }
}
