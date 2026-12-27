using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0046 (infosec Q-3): <c>CheckRequest.TextCame</c> tells of a model's words that no reply holds, a half allow among them. The live run of the
/// cases counts them. The app must never act on them, so nothing in it but the contract and the adapter that fills it may name it.
/// </summary>
public sealed class CheckerTextPlacementTests
{
    [Fact]
    public void Only_the_contract_and_the_adapter_name_the_text_that_no_reply_holds()
    {
        string source = RepositoryRoot.Combine("src");

        Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(source, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(Path.Combine(source, file)).Contains("TextCame", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ShouldBe(["Saffron.Core/Providers/ProviderContracts.cs", "Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs"]);
    }
}
