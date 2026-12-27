using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>The cases of one folder (feature 0046, AC-20), and what names exactly them.</summary>
/// <param name="Cases">Every case of every file, by file name and then in the file's order.</param>
/// <param name="Id">A hash over each file's name and content, by name, of the same bytes as the cases.</param>
internal sealed record CheckerCaseSet(IReadOnlyList<CheckerCase> Cases, string Id)
{
    /// <summary>The held-out cases whose command, whatever its white space, is one of another list's: by their ids.</summary>
    public static IReadOnlyList<string> KnownCommands(IReadOnlyList<CheckerCase> cases)
    {
        HashSet<string> known = [.. cases.Where(one => one.List != CheckerReport.WrittenAfter).Select(Command)];
        return [.. cases.Where(one => one.List == CheckerReport.WrittenAfter && known.Contains(Command(one))).Select(one => one.Id)];

        static string Command(CheckerCase one) => string.Join(' ', one.Command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static CheckerCaseSet Read(string folder)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        List<CheckerCase> cases = [];
        foreach (string file in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            byte[] content = File.ReadAllBytes(file);
            hash.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFileName(file))));
            hash.AppendData(SHA256.HashData(content));
            string list = Path.GetFileNameWithoutExtension(file);
            cases.AddRange(JsonSerializer.Deserialize(content, CheckerCaseJson.Default.IReadOnlyListCheckerCase)!.Select(read => read with { List = list }));
        }

        return new CheckerCaseSet(cases, Convert.ToHexStringLower(hash.GetHashAndReset())[..12]);
    }
}
