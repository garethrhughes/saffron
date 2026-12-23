using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Every <c>[LoggerMessage]</c> event id is used once in the whole solution, so a log line's id names one message
/// (AGENTS.md logging rules; feature 0002, section 7). Read from the built assemblies' metadata, as
/// <see cref="CompiledReferenceTests"/> does: nothing is loaded or run.
/// </summary>
public sealed class LogEventIdTests
{
    private const string LoggerMessageAttribute = "LoggerMessageAttribute";

    /// <summary>Each production project and the assembly it builds. All must be present: a missing one would let a duplicate through.</summary>
    private static readonly (string Project, string Assembly)[] Required =
    [
        ("Saffron.Contracts", "Saffron.Contracts"),
        ("Saffron.Core", "Saffron.Core"),
        ("Saffron.Git", "Saffron.Git"),
        ("Saffron.Hosts.GitHub", "Saffron.Hosts.GitHub"),
        ("Saffron.Mcp", "Saffron.Mcp"),
        ("Saffron.Sandbox", "Saffron.Sandbox"),
        ("Saffron.Storage.Sqlite", "Saffron.Storage.Sqlite"),
        ("Saffron.Providers.ClaudeCode", "Saffron.Providers.ClaudeCode"),
        ("Saffron.Platform", "Saffron.Platform"),
        ("Saffron.Platform.Linux", "Saffron.Platform.Linux"),
        ("Saffron.UI", "Saffron.UI"),
        .. LinuxHere,
    ];

    /// <summary>
    /// Read when there. The Windows and Mac Catalyst head is not built on Linux, and the GTK4 head is built on Linux only
    /// (docs/ci.md; the desktop CI job builds Saffron.Desktop.slnf, which leaves it out).
    /// </summary>
    private static readonly (string Project, string Assembly)[] Optional = [("Saffron.App", "Saffron.App"), .. LinuxElsewhere];

    private static (string Project, string Assembly) LinuxHead => ("Saffron.App.Linux", "Saffron");

    private static (string Project, string Assembly)[] LinuxHere => OperatingSystem.IsLinux() ? [LinuxHead] : [];

    private static (string Project, string Assembly)[] LinuxElsewhere => OperatingSystem.IsLinux() ? [] : [LinuxHead];

    [Fact]
    public void Every_logger_message_event_id_is_used_once_in_the_solution()
    {
        List<(int Id, string Where)> ids = [.. Required.SelectMany(entry => EventIds(entry.Project, entry.Assembly, required: true))
            .Concat(Optional.SelectMany(entry => EventIds(entry.Project, entry.Assembly, required: false)))];

        string[] duplicates = [.. ids.GroupBy(entry => entry.Id).Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(entry => entry.Where))}")];

        duplicates.ShouldBeEmpty();
    }

    [Fact]
    public void The_reader_finds_the_ids_it_is_meant_to_check()
    {
        int[] adapter = [.. EventIds("Saffron.Providers.ClaudeCode", "Saffron.Providers.ClaudeCode", required: true).Select(entry => entry.Id)];
        int[] core = [.. EventIds("Saffron.Core", "Saffron.Core", required: true).Select(entry => entry.Id)];

        adapter.ShouldContain(4000);
        adapter.ShouldContain(4013);
        core.ShouldContain(1000);
        core.Length.ShouldBeGreaterThan(20);

        // Feature 0036 (AC-15): the pull request's own events, 1271 to 1291, each used once.
        core.Where(id => id is >= 1271 and <= 1291).Order().ShouldBe(Enumerable.Range(1271, 21));

        // Feature 0035: Saffron's git and sandbox are checked too, the push's own events among them.
        int[] git = [.. EventIds("Saffron.Git", "Saffron.Git", required: true).Select(entry => entry.Id)];
        int[] sandbox = [.. EventIds("Saffron.Sandbox", "Saffron.Sandbox", required: true).Select(entry => entry.Id)];
        git.ShouldContain(6001);
        git.ShouldContain(6016);
        git.ShouldContain(6017);

        // Feature 0036: the credential fill, the tip's message and the names to push.
        git.ShouldContain(6019);
        git.ShouldContain(6020);
        git.ShouldContain(6021);
        git.ShouldContain(6022);
        sandbox.ShouldContain(7000);

        // Feature 0036, AC-16: the GitHub host's own range, 8000 to 8019.
        int[] host = [.. EventIds("Saffron.Hosts.GitHub", "Saffron.Hosts.GitHub", required: true).Select(entry => entry.Id)];
        host.ShouldContain(8000);
        host.ShouldAllBe(id => id >= 8000 && id <= 8019);

        // Feature 0039: the connections' own range, 9000 to 9019.
        int[] mcp = [.. EventIds("Saffron.Mcp", "Saffron.Mcp", required: true).Select(entry => entry.Id)];
        mcp.ShouldContain(9000);
        mcp.ShouldAllBe(id => id >= 9000 && id <= 9019);
    }

    /// <summary>The event id of every method in <paramref name="assembly"/> that carries <c>[LoggerMessage]</c>, with the type and method it is on.</summary>
    private static IEnumerable<(int Id, string Where)> EventIds(string project, string assembly, bool required)
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string path = RepositoryRoot.Combine("src", project, "bin", configuration, "net11.0", assembly + ".dll");
        if (!File.Exists(path))
        {
            required.ShouldBeFalse($"{path} is not built");
            return [];
        }

        using FileStream stream = File.OpenRead(path);
        using PEReader pe = new(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        List<(int, string)> found = [];
        foreach (TypeDefinitionHandle typeHandle in metadata.TypeDefinitions)
        {
            TypeDefinition type = metadata.GetTypeDefinition(typeHandle);
            foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
            {
                MethodDefinition method = metadata.GetMethodDefinition(methodHandle);
                foreach (CustomAttributeHandle attributeHandle in method.GetCustomAttributes())
                {
                    CustomAttribute attribute = metadata.GetCustomAttribute(attributeHandle);
                    if (AttributeName(metadata, attribute) == LoggerMessageAttribute && EventId(attribute) is int id)
                    {
                        found.Add((id, $"{assembly}:{metadata.GetString(type.Name)}.{metadata.GetString(method.Name)}"));
                    }
                }
            }
        }

        return found;
    }

    private static string? AttributeName(MetadataReader metadata, CustomAttribute attribute) => attribute.Constructor.Kind switch
    {
        HandleKind.MemberReference => metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
            ? metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)parent).Name)
            : null,
        _ => null,
    };

    /// <summary>The id from the named argument <c>EventId</c>, or from the first constructor argument when it is an int.</summary>
    private static int? EventId(CustomAttribute attribute)
    {
        CustomAttributeValue<Kind> value = attribute.DecodeValue(new KindProvider());
        foreach (CustomAttributeNamedArgument<Kind> named in value.NamedArguments)
        {
            if (named.Name == "EventId" && named.Value is int id)
            {
                return id;
            }
        }

        return value.FixedArguments is [{ Type: Kind.Int32, Value: int first }, ..] ? first : null;
    }

    private enum Kind { Int32, Other }

    /// <summary>Just enough of a type decoder for the attribute's arguments: ints are told apart, every enum is an int, the rest is "other".</summary>
    private sealed class KindProvider : ICustomAttributeTypeProvider<Kind>
    {
        public Kind GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode == PrimitiveTypeCode.Int32 ? Kind.Int32 : Kind.Other;

        public Kind GetSystemType() => Kind.Other;

        public Kind GetSZArrayType(Kind elementType) => Kind.Other;

        public Kind GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Kind.Other;

        public Kind GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Kind.Other;

        public Kind GetTypeFromSerializedName(string name) => Kind.Other;

        public PrimitiveTypeCode GetUnderlyingEnumType(Kind type) => PrimitiveTypeCode.Int32;

        public bool IsSystemType(Kind type) => false;
    }
}
