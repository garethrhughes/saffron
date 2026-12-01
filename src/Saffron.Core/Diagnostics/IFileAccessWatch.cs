namespace Saffron.Core.Diagnostics;

/// <summary>
/// Watches files for being opened during a preflight run (feature 0004, section 7.3, tier 2 chosen by V2c-3, Z-2): the
/// canary's <c>CLAUDE.md</c> files and rules file. Linux implements it with inotify <c>IN_OPEN</c>; elsewhere
/// <see cref="IsSupported"/> is false and the signal is checked by hand (M-C5).
/// </summary>
public interface IFileAccessWatch
{
    bool IsSupported { get; }

    /// <summary>Starts watching <paramref name="files"/>. Disposing the handle stops it.</summary>
    IFileAccessWatchHandle Watch(IReadOnlyList<string> files);
}

public interface IFileAccessWatchHandle : IDisposable
{
    /// <summary>Which of the watched files were opened since the watch started; read after the watched process has gone.</summary>
    IReadOnlyList<string> Opened();
}
