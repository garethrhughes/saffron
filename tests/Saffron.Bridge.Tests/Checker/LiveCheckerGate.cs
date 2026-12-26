namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Feature 0046, AC-20: what keeps the live run from starting by accident. Its script puts a value it has just made in a file of the run's own
/// folder and gives the same value to the test, which takes the file away: variables left in a shell, or copied from a note, start
/// nothing. It stops accidents. A program that runs as the same user and means to can make such a file too.
/// </summary>
internal static class LiveCheckerGate
{
    public const string FileName = "once";

    private const int LeastCharacters = 32;

    public static bool Opens(string? root, string? value)
    {
        if (string.IsNullOrEmpty(root) || value is null || value.Length < LeastCharacters)
        {
            return false;
        }

        // A test project, whose script made this folder for the run; no one else names it.
        string file = Path.Combine(root, FileName);
        if (!File.Exists(file) || File.ReadAllText(file) != value) // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine
        {
            return false;
        }

        File.Delete(file);
        return true;
    }
}
