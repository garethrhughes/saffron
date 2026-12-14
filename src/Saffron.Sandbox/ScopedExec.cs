using System.Runtime.InteropServices;
using System.Text;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0068, point 10 (infosec M-2), as built in feature 0024's round 2: the small mode of Saffron's own binary that starts a
/// network run's bwrap. Landlock restricts the thread that asks, and every thread and process it makes after; scoping a
/// thread of the app itself would leak into whatever that thread made (its child-reaping and pool threads, and so later
/// unrelated commands), and .NET runs none of our code between fork and exec. So the app starts itself with
/// <see cref="Mark"/> first: that short-lived process sets no_new_privs, scopes itself so nothing in it can reach an abstract
/// socket made outside it, and execs <see cref="LinuxCommandSandbox.BwrapPath"/> with the arguments it was given, the
/// descriptors it inherited and an empty environment. bwrap and the command inherit the scope; nothing of the app is
/// restricted. It execs bwrap and nothing else. A later helper mode (feature 0025) can be a second mark beside this one.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public static unsafe partial class ScopedExec
{
    /// <summary>The first argument that asks for this mode.</summary>
    public const string Mark = "--saffron-scoped-exec";

    /// <summary>The exit code when the mode refuses or cannot scope: a shell's "found but could not run".</summary>
    public const int Refused = 126;

    private const string LibC = "libc";

    /// <summary>Whether <paramref name="args"/> ask for this mode: <see cref="Mark"/> first. The app's <c>Main</c> asks before anything else.</summary>
    public static bool IsAsked(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count > 0 && args[0] == Mark;
    }

    /// <summary>
    /// Scopes this process and execs bwrap with <paramref name="args"/> after the mark and bwrap's path; returns only when it
    /// could not, with <see cref="Refused"/>, having written one line to standard error (the run's, which the self-test reads).
    /// Anything but the distribution's bwrap is refused before anything is scoped.
    /// </summary>
    public static int Run(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (!IsAsked(args) || args.Count < 2 || args[1] != LinuxCommandSandbox.BwrapPath)
        {
            return Failed("only " + LinuxCommandSandbox.BwrapPath + " may be started");
        }

        try
        {
            Landlock.ScopeThisThread();
        }
        catch (IOException refused)
        {
            return Failed("Landlock refused the scope (" + refused.HResult + ")");
        }

        nint[] argv = new nint[args.Count];
        nint[] envp = [0];
        try
        {
            for (int index = 1; index < args.Count; index++)
            {
                argv[index - 1] = Marshal.StringToCoTaskMemUTF8(args[index]);
            }

            argv[^1] = 0;
            fixed (nint* arguments = argv)
            fixed (nint* environment = envp)
            {
                _ = execve(LinuxCommandSandbox.BwrapPath, arguments, environment);
            }

            return Failed("bwrap could not be started (" + Marshal.GetLastPInvokeError() + ")");
        }
        finally
        {
            foreach (nint argument in argv)
            {
                Marshal.FreeCoTaskMem(argument);
            }
        }
    }

    private static int Failed(string why)
    {
        // The one place this mode writes: there is no log, and the run's standard error is where the sandbox looks.
        using Stream error = Console.OpenStandardError();
        error.Write(Encoding.UTF8.GetBytes("saffron: scoped exec: " + why + "\n"));
        return Refused;
    }

    [LibraryImport(LibC, EntryPoint = "execve", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int execve(string path, nint* argv, nint* envp);
}

/// <summary>
/// How the sandbox starts Saffron's own binary in <see cref="ScopedExec"/>'s mode: the program, what goes before the mark (the
/// app's assembly, under the <c>dotnet</c> host), and the only environment it is given (where the .NET runtime is, for a
/// build that is not self-contained). Built once, by the composition root, from this process.
/// </summary>
public sealed record ScopeWrapper(string Program, IReadOnlyList<string> LeadingArguments, IReadOnlyDictionary<string, string> Environment)
{
    /// <summary>What a framework-dependent apphost needs to find the runtime; nothing else of the app's environment is passed.</summary>
    private static readonly string[] RuntimeVariables = ["DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64"];

    /// <summary>
    /// The wrapper for the process at <paramref name="processPath"/> (<c>Environment.ProcessPath</c>), whose entry assembly is
    /// <paramref name="entryAssembly"/>; null without a process path. Where the runtime is comes from <c>DOTNET_ROOT</c>, else
    /// from <paramref name="runtimeDirectory"/> (the shared runtime this process runs on, <c>&lt;root&gt;/shared/Microsoft.NETCore.App/&lt;version&gt;/</c>);
    /// a self-contained build needs neither.
    /// </summary>
    public static ScopeWrapper? ForThisProcess(string? processPath, string? entryAssembly, Func<string, string?> environment, string? runtimeDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (string.IsNullOrEmpty(processPath))
        {
            return null;
        }

        bool underHost = Path.GetFileNameWithoutExtension(processPath) == "dotnet";
        if (underHost && string.IsNullOrEmpty(entryAssembly))
        {
            return null;
        }

        Dictionary<string, string> passed = new(StringComparer.Ordinal);
        foreach (string name in RuntimeVariables)
        {
            if (environment(name) is { Length: > 0 } value)
            {
                passed[name] = value;
            }
        }

        if (passed.Count == 0 && SharedRuntimeRoot(runtimeDirectory) is string root)
        {
            passed[RuntimeVariables[0]] = root;
        }

        return new ScopeWrapper(processPath, underHost ? [entryAssembly!] : [], passed);
    }

    /// <summary>The install root of a shared runtime folder (<c>&lt;root&gt;/shared/Microsoft.NETCore.App/&lt;version&gt;</c>); null for any other folder.</summary>
    private static string? SharedRuntimeRoot(string? runtimeDirectory)
    {
        string[] steps = (runtimeDirectory ?? string.Empty).TrimEnd('/').Split('/');
        return steps.Length > 3 && steps[^3] == "shared" && steps[^2] == "Microsoft.NETCore.App" ? string.Join('/', steps[..^3]) : null;
    }
}
