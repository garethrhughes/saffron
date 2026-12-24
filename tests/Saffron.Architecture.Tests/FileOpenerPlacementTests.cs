using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// "Open the file" (feature 0040, AC-10) opens the connections file the engine named and nothing else: the opener is asked in one place, with
/// <c>ConnectionGroup.Path</c>, so no path from a text on the page, a file or a server reaches the desktop. GTK's file launcher is used in one file.
/// </summary>
public sealed partial class FileOpenerPlacementTests
{
    private const string Asker = "src/Saffron.UI/Settings/ConnectionsViewModel.cs";
    private const string Launcher = "src/Saffron.Platform.Linux/Links/Gtk4FileOpener.cs";

    [GeneratedRegex(@"\bIFileOpener\b")]
    private static partial Regex Opener();

    [Fact]
    public void Only_the_connections_page_is_given_the_opener()
    {
        FilesWith(Opener(), "Saffron.UI").ShouldBe([Asker]);
        FilesWith(Opener(), "Saffron.Core").ShouldBeEmpty();
        FilesWith(Opener(), "Saffron.Mcp").ShouldBeEmpty();
    }

    [Fact]
    public void It_is_asked_once_with_the_path_the_engine_gave()
    {
        string page = File.ReadAllText(RepositoryRoot.Combine(Asker.Split('/')));

        Regex.Count(page, @"\.OpenAsync\(").ShouldBe(1);
        page.ShouldContain("_state?.Groups[0] is not { Path: string path } users", Case.Sensitive);
        page.ShouldContain("files.OpenAsync(path, CancellationToken.None)", Case.Sensitive);
    }

    [Fact]
    public void Gtks_file_launcher_is_used_in_one_file() =>
        Directory.GetDirectories(RepositoryRoot.Combine("src")).SelectMany(project => FilesWith(LauncherWord(), Path.GetFileName(project))).ShouldBe([Launcher]);

    [GeneratedRegex(@"Gtk\.FileLauncher\.New|xdg-open|LaunchDefaultForUri", RegexOptions.IgnoreCase)]
    private static partial Regex LauncherWord();

    private static string[] FilesWith(Regex word, string project) =>
    [
        .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", project), "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal))
            .Where(file => word.IsMatch(File.ReadAllText(RepositoryRoot.Combine(file.Split('/')))))
            .Order(StringComparer.Ordinal),
    ];
}
