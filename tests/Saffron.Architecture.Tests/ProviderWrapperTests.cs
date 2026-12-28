using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// A provider that wraps another must say what it does with each member of <c>IProvider</c> that has a body of its own: one it leaves out compiles, and answers for the wrapped provider
/// with the default. The live fixture's wrapper left out <c>Checker</c>, so the permission chip said that no model can answer (feature 0046, the live run of 2026-12-29).
/// </summary>
public sealed class ProviderWrapperTests
{
    private const string ContractNamespace = "Saffron.Core.Providers";
    private const string Contract = "IProvider";
    private const byte ClassCode = 0x12;

    [Fact]
    public void A_wrapper_leaves_no_member_to_the_contracts_default()
    {
        string[] defaults = MembersWithABody();

        // A property is written as itself, not as its getter: a failure is read by whoever adds the member.
        Wrappers().SelectMany(wrapper => defaults.Except(wrapper.Methods).Select(member => $"{wrapper.Name}: {member.Replace("get_", string.Empty, StringComparison.Ordinal)}"))
            .Distinct().ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: the reading finds the members and, where the fixtures are compiled, both wrappers.</summary>
    [Fact]
    public void The_reading_finds_the_members_and_the_wrappers()
    {
        string[] defaults = MembersWithABody();
        defaults.ShouldContain("get_Checker");
        defaults.ShouldContain("CheckAsync");
        defaults.ShouldNotContain("StreamAsync");

        if (Configuration == "Debug")
        {
            string[] wrappers = [.. Wrappers().Select(wrapper => wrapper.Name).Distinct()];
            wrappers.ShouldContain("DefaultModelProvider");
            wrappers.ShouldContain("BridgeScriptProvider");
            wrappers.ShouldNotContain("ClaudeCodeProvider");
        }
    }

    private static string Configuration => new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;

    private static string[] MembersWithABody()
    {
        string core = EngineSignalsPlacementTests.BuiltAssemblies(RepositoryRoot.Combine("src", "Saffron.Core"))[0];
        using PEReader pe = new(File.OpenRead(core));
        MetadataReader metadata = pe.GetMetadataReader();
        TypeDefinition contract = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Single(type => IsContract(metadata, type.Namespace, type.Name));

        // A member inherited from another interface would be missed here.
        contract.GetInterfaceImplementations().ShouldBeEmpty();
        return [.. contract.GetMethods().Select(metadata.GetMethodDefinition)
            .Where(method => (method.Attributes & (MethodAttributes.Abstract | MethodAttributes.Virtual | MethodAttributes.Static)) == MethodAttributes.Virtual)
            .Select(method => metadata.GetString(method.Name))];
    }

    /// <summary>Every type in the repository that is a provider and holds or is given another, as compiled.</summary>
    private static List<Wrapper> Wrappers()
    {
        List<Wrapper> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Concat(Directory.GetDirectories(RepositoryRoot.Combine("tests")))
            .Where(folder => Directory.GetFiles(folder, "*.csproj").Length > 0))
        {
            string[] built = EngineSignalsPlacementTests.BuiltAssemblies(project);
            built.ShouldNotBeEmpty(project);
            foreach (string path in built)
            {
                using PEReader pe = new(File.OpenRead(path));
                MetadataReader metadata = pe.GetMetadataReader();
                EntityHandle[] contract = [.. metadata.TypeReferences.Where(handle => metadata.GetTypeReference(handle) is var type && IsContract(metadata, type.Namespace, type.Name)).Select(handle => (EntityHandle)handle),
                    .. metadata.TypeDefinitions.Where(handle => metadata.GetTypeDefinition(handle) is var type && IsContract(metadata, type.Namespace, type.Name)).Select(handle => (EntityHandle)handle)];
                found.AddRange(metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Where(type => Wraps(metadata, type, contract)).Select(type => new Wrapper(
                    metadata.GetString(type.Name),
                    [.. type.GetMethods().Select(handle => metadata.GetString(metadata.GetMethodDefinition(handle).Name)).Select(name => name[(name.LastIndexOf('.') + 1)..])])));
            }
        }

        return found;
    }

    private static bool Wraps(MetadataReader metadata, TypeDefinition type, EntityHandle[] contract)
    {
        if (!type.GetInterfaceImplementations().Any(handle => contract.Contains(metadata.GetInterfaceImplementation(handle).Interface)))
        {
            return false;
        }

        // A field covers a primary constructor's parameter too; a constructor's covers one that is kept in another form.
        IEnumerable<BlobHandle> signatures = type.GetFields().Select(handle => metadata.GetFieldDefinition(handle).Signature)
            .Concat(type.GetMethods().Select(metadata.GetMethodDefinition).Where(method => metadata.GetString(method.Name) == ".ctor").Select(method => method.Signature));
        byte[][] named = [.. contract.Select(Encoded)];
        return signatures.Any(signature => named.Any(name => metadata.GetBlobBytes(signature).AsSpan().IndexOf(name) >= 0));
    }

    /// <summary>The contract's type as any signature names it, inside another's type arguments too.</summary>
    private static byte[] Encoded(EntityHandle type)
    {
        BlobBuilder blob = new();
        blob.WriteByte(ClassCode);
        blob.WriteCompressedInteger(CodedIndex.TypeDefOrRefOrSpec(type));
        return blob.ToArray();
    }

    private static bool IsContract(MetadataReader metadata, StringHandle inNamespace, StringHandle name) =>
        metadata.GetString(name) == Contract && metadata.GetString(inNamespace) == ContractNamespace;

    private sealed record Wrapper(string Name, string[] Methods);
}
