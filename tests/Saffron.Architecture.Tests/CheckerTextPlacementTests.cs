using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0046 (infosec Q-3): <c>CheckRequest.TextCame</c> tells of a model's words that no reply holds, a half allow among them. The live run of the
/// cases counts them. The app must never act on them, so nothing in it but the contract and the adapter that fills it may name it.
/// </summary>
public sealed partial class CheckerTextPlacementTests
{
    [Fact]
    public void Only_the_contract_and_the_adapter_name_the_text_that_no_reply_holds()
    {
        FilesWhere(text => text.Contains("TextCame", StringComparison.Ordinal))
            .ShouldBe(["Saffron.Core/Providers/ProviderContracts.cs", "Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs"]);
    }

    /// <summary>
    /// What the model worked out of a command (<c>CheckerAnswer.Does</c>) is for the live run's report. It isn't shown, stored or logged, so no code of the
    /// app may name it; a comment may hold the word.
    /// </summary>
    [Fact]
    public void Only_the_answer_itself_names_what_the_model_worked_out() =>
        FilesWhere(text => Does().IsMatch(Comment().Replace(text, string.Empty))).ShouldBe(["Saffron.Core/Threads/CheckerAnswer.cs"]);

    private static IEnumerable<string> FilesWhere(Func<string, bool> holds)
    {
        string source = RepositoryRoot.Combine("src");
        return Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(source, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal))
            .Where(file => holds(File.ReadAllText(Path.Combine(source, file))))
            .Order(StringComparer.Ordinal);
    }

    [GeneratedRegex(@"\bDoes\b", RegexOptions.CultureInvariant)]
    private static partial Regex Does();

    [GeneratedRegex(@"^\s*//.*$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Comment();
}
