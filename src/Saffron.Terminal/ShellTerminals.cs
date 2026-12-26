using Saffron.Core.Shells;

namespace Saffron.Terminal;

/// <summary>Core's <see cref="IShellTerminals"/> (feature 0045, AC-6).</summary>
public sealed class ShellTerminals(TimeProvider time) : IShellTerminals
{
    public IShellTerminal Start(IShellProcess process, ShellTerminalStart start) => new ShellTerminal(process, start, time);
}
