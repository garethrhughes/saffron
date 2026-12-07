namespace Saffron.Core.Definitions;

/// <summary>
/// Which of a skill's files are code (feature 0012, section 8), for Safety's sentence: a file that starts with <c>#!</c>, a
/// native binary (ELF, Mach-O, PE), or a script's extension. Markdown, text and data are not.
/// </summary>
public static class SkillScripts
{
    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".sh", ".bash", ".zsh", ".fish", ".py", ".js", ".mjs", ".cjs", ".ts", ".rb", ".pl", ".php", ".lua", ".ps1", ".bat", ".cmd",
        ".exe", ".dll", ".so", ".dylib", ".jar",
    };

    private static ReadOnlySpan<byte> MachO64 => [0xCF, 0xFA, 0xED, 0xFE];

    private static ReadOnlySpan<byte> MachO32 => [0xCE, 0xFA, 0xED, 0xFE];

    private static ReadOnlySpan<byte> Universal => [0xCA, 0xFE, 0xBA, 0xBE];

    public static bool IsCode(string path, ReadOnlySpan<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(path);
        return CodeExtensions.Contains(Path.GetExtension(path))
            || bytes.StartsWith("#!"u8)
            || bytes.StartsWith("\u007FELF"u8)
            || bytes.StartsWith("MZ"u8)
            || bytes.StartsWith(MachO64) || bytes.StartsWith(MachO32) || bytes.StartsWith(Universal);
    }
}
