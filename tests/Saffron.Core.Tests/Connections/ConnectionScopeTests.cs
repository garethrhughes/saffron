using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0040, AC-22: whose file a connection is from is part of everything Saffron names it by.</summary>
public sealed class ConnectionScopeTests
{
    private static readonly ConnectionDefinition Notes = new("notes", "server", ["a", "b"], new Dictionary<string, ConnectionSwitch>(), [], ["TOKEN"]);

    [Fact]
    public void A_scope_is_read_back_as_what_it_was_written_from()
    {
        foreach (ConnectionRef connection in (ConnectionRef[])[ConnectionRef.User("notes"), new("p1", "notes"), new("user", "notes"), new("project:x", "notes")])
        {
            ConnectionScope.Read(ConnectionScope.Of(connection), "notes").ShouldBe(connection);
        }

        Should.Throw<FormatException>(() => ConnectionScope.Read("someone", "notes"));
    }

    [Fact]
    public void No_two_connections_have_one_folder()
    {
        string[] folders = [.. new ConnectionRef[] { ConnectionRef.User("notes"), new("p1", "notes"), new("p2", "notes"), new("p1", "other"), new("P1", "notes"), new("../p1", "notes") }.Select(ConnectionScope.FolderName)];

        folders.ShouldBeUnique();
        folders[0].ShouldBe("notes");
        folders.ShouldAllBe(name => name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-' || c == '_'));
    }

    /// <summary>What an allowance and "seen before" are tied to. A value's name is part of how a server is run.</summary>
    [Fact]
    public void A_tool_is_another_when_its_connection_its_file_or_any_part_of_how_it_is_run_is()
    {
        Notes.DefinedBy().ShouldBe((Notes with { Tools = new Dictionary<string, ConnectionSwitch> { ["x"] = ConnectionSwitch.Off }, Agents = [ConnectionAgent.Assistant] }).DefinedBy());
        new[]
        {
            Notes,
            Notes with { ProjectId = "p1" },
            Notes with { ProjectId = "p2" },
            Notes with { Id = "other" },
            Notes with { Command = "another" },
            Notes with { Arguments = ["a"] },
            Notes with { Arguments = ["a", "b", "TOKEN"], EnvironmentNames = [] },
            Notes with { EnvironmentNames = [] },
            Notes with { EnvironmentNames = ["OTHER"] },
        }.Select(each => each.DefinedBy()).ShouldBeUnique();
    }

    [Fact]
    public void Nothing_that_names_a_connection_says_its_name()
    {
        ConnectionRef connection = new("p1", "notes");

        $"{connection} {new Core.Storage.ConnectionToolKey(connection, "find")}".ShouldBe("ConnectionRef ConnectionToolKey");
    }
}
