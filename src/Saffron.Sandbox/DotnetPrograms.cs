using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// Whether a process is one of .NET's own build servers or part of a test run, by its command line (issue #31): both keep sockets
/// open past what the user sees, under names (<c>dotnet</c>) that do not say which. For the words of the user's row only.
/// </summary>
internal static class DotnetPrograms
{
    /// <summary>MSBuild's nodes that wait for another build: a worker (1) and the build server (8). Others end with their build.</summary>
    private static readonly string[] WaitingNodes = ["/nodemode:1", "/nodemode:8"];

    /// <summary>What .NET's test platforms are called, and the option one gives each test program it starts.</summary>
    private static readonly string[] TestPrograms = ["testhost", "testhost.x86", "vstest.console"];
    private const string TestPipe = "--dotnet-test-pipe";

    public static SocketHolderKind KindOf(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Count == 0)
        {
            return SocketHolderKind.Program;
        }

        string program = Path.GetFileName(arguments[0]);
        List<string> given = [.. arguments.Skip(1)];
        if (program == "dotnet")
        {
            if (given is ["test", ..])
            {
                return SocketHolderKind.DotnetTestRun;
            }

            // `dotnet a.dll ...`, or `dotnet exec <options> a.dll ...`. Any other command of dotnet's is its own program.
            int assembly = given is ["exec", ..] ? given.FindIndex(IsAssembly) : given is [string first, ..] && IsAssembly(first) ? 0 : -1;
            if (assembly < 0)
            {
                return SocketHolderKind.Program;
            }

            program = Path.GetFileNameWithoutExtension(given[assembly]);
            given = given[(assembly + 1)..];
        }

        return program switch
        {
            "MSBuild" when given.Any(each => WaitingNodes.Contains(each, StringComparer.OrdinalIgnoreCase)) => SocketHolderKind.DotnetBuildServer,
            "VBCSCompiler" => SocketHolderKind.DotnetBuildServer,
            "rzc" when given is ["server", ..] => SocketHolderKind.DotnetBuildServer,
            _ when TestPrograms.Contains(program, StringComparer.Ordinal) || given.Contains(TestPipe, StringComparer.Ordinal) => SocketHolderKind.DotnetTestRun,
            _ => SocketHolderKind.Program,
        };
    }

    private static bool IsAssembly(string argument) => argument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
}
