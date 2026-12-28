using System.Reflection;
using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>What the agent is told of a refusal is as it was before the user's row had words of its own (feature 0047, D-S25).</summary>
public sealed class AgentIsToldTests
{
    private static IEnumerable<(string Name, string Text)> Constants(Type type) => type
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field is { IsLiteral: true } && field.FieldType == typeof(string))
        .Select(field => (field.Name, (string)field.GetRawConstantValue()!));

    private static string Now() => string.Join('\n', new[]
    {
        Constants(typeof(SandboxReasons)).Select(reason => (Name: "For " + reason.Name, Text: SandboxMessages.For(reason.Text))),
        Constants(typeof(SandboxReasons)).Select(reason => (Name: "Cause " + reason.Name, Text: SandboxMessages.Cause(reason.Text))),
        [("For another", SandboxMessages.For("another")), ("Cause another", SandboxMessages.Cause("another"))],
        Constants(typeof(PermissionMessages)).Select(message => (Name: "Permission " + message.Name, message.Text)),
        [("Status unknown", CommandRunner.StatusUnknownNote), ("Ran without the network", CommandRunner.RanWithoutNetworkNote)],
    }.SelectMany(each => each).OrderBy(each => each.Name, StringComparer.Ordinal).Select(each => each.Name + ": " + each.Text));

    [Fact]
    public void Every_refusal_the_agent_reads_is_byte_for_byte_as_it_was()
    {
        using Stream kept = typeof(AgentIsToldTests).Assembly.GetManifestResourceStream("AgentIsTold.txt")!;
        using StreamReader reader = new(kept);

        Now().ShouldBe(reader.ReadToEnd().TrimEnd('\n'));
    }
}
