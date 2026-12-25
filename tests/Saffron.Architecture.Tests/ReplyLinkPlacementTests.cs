using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0041, AC-13 and AC-13a: a link of a reply is opened in one way, by the dialog that showed its address. GTK's launcher is used only in the
/// platform's Links folder, nothing draws a link GTK would open by itself, and no agent, tool or command reaches the opener.
/// </summary>
public sealed partial class ReplyLinkPlacementTests
{
    private const string Dialog = "src/Saffron.UI/Threads/ReplyLinkDialog.cs";
    private const string Services = "src/Saffron.UI/Threads/ThreadViewModel.cs";
    private const string Links = "src/Saffron.Platform.Linux/Links/";
    private const string Declaration = "src/Saffron.Contracts/Windowing/IReplyLinkOpener.cs";

    [GeneratedRegex(@"\bUriLauncher\b|\bAppInfoHelper\b|LaunchDefaultForUri|\bshow_uri|\bShowUri\b|xdg-open|\bILauncher\b|\bIBrowser\b|\b(Launcher|Browser)\.(Default|OpenAsync|TryOpenAsync)\b|UseShellExecute\s*=\s*true", RegexOptions.IgnoreCase)]
    private static partial Regex OpensAPage();

    [GeneratedRegex(@"\bLinkButton\b|OnActivateLink|<a href", RegexOptions.IgnoreCase)]
    private static partial Regex DrawsALink();

    [GeneratedRegex(@"\bIReplyLinkOpener\b|\bGtk4ReplyLinkOpener\b")]
    private static partial Regex Opener();

    [Fact]
    public void Only_the_links_folder_opens_a_page() =>
        FilesWith(OpensAPage()).ShouldBe([Links + "Gtk4LinkOpener.cs", Links + "Gtk4ReplyLinkOpener.cs", Links + "Gtk4SignInPageOpener.cs"]);

    [Fact]
    public void Nothing_draws_a_link_that_gtk_opens_by_itself() => FilesWith(DrawsALink()).ShouldBeEmpty();

    /// <summary>Named where it is declared, made, handed over and used, and used by the dialog alone.</summary>
    [Fact]
    public void Only_the_dialog_uses_the_opener()
    {
        FilesWith(Opener()).ShouldBe(
        [
            "src/Saffron.App.Linux/AppLifetime.cs",
            "src/Saffron.App.Linux/Fidelity/MauiProgram.Fixtures.cs",
            "src/Saffron.App.Linux/Gtk4Shell.cs",
            "src/Saffron.App.Linux/MauiProgram.cs",
            Declaration,
            Links + "Gtk4ReplyLinkOpener.cs",
            Services,
        ]);
        FilesWith(LinksProperty(), "Saffron.UI").ShouldBe([Dialog, Services]);
        LinksProperty().Count(TextOf(Services)).ShouldBe(1, "it is declared there, and handed to the dialog with everything else");
    }

    [GeneratedRegex(@"\bISignInPageOpener\b|\bGtk4SignInPageOpener\b")]
    private static partial Regex SignInOpener();

    /// <summary>Feature 0043, AC-10: the page of a sign-in is opened by the sign-in the user pressed for, and nothing else has the opener.</summary>
    [Fact]
    public void Only_a_sign_in_opens_its_page()
    {
        const string attempts = "src/Saffron.Core/Connections/SignInAttempts.cs";
        FilesWith(SignInOpener()).ShouldBe(
        [
            "src/Saffron.App.Linux/Composition/EngineServices.cs",
            "src/Saffron.App.Linux/Gtk4Shell.cs",
            "src/Saffron.Core/Connections/ConnectionsPage.cs",
            "src/Saffron.Core/Connections/ISignInWeb.cs",
            attempts,
            "src/Saffron.Core/Hosting/SaffronEngine.cs",
            Links + "Gtk4SignInPageOpener.cs",
        ]);
        Regex.Count(TextOf(attempts), @"\bOpener\.OpenAsync\(").ShouldBe(1);
        string composition = TextOf("src/Saffron.App.Linux/Composition/EngineServices.cs");
        composition.ShouldContain("SignInPages = provider.GetRequiredService<Gtk4SignInPageOpener>()", Case.Sensitive);
        composition.ShouldContain("SignInWeb = new Saffron.Mcp.SignInWeb(", Case.Sensitive);
    }

    /// <summary>
    /// The app has the real one. Without it every link would be text with its address, and nothing would say why: the fixtures all bring one of their own. So
    /// the app doesn't start without it, nor without a clipboard.
    /// </summary>
    [Fact]
    public void The_app_opens_links_with_the_real_opener()
    {
        TextOf("src/Saffron.App.Linux/MauiProgram.cs").ShouldContain("AddSingleton<IReplyLinkOpener>(services => services.GetRequiredService<Gtk4ReplyLinkOpener>())", Case.Sensitive);
        string composition = TextOf("src/Saffron.App.Linux/AppLifetime.cs");
        composition.ShouldContain("LinkOpener = services.GetRequiredService<IReplyLinkOpener>()", Case.Sensitive);
        composition.ShouldContain("Clipboard = services.GetRequiredService<IClipboardWriter>()", Case.Sensitive);
    }

    /// <summary>It is asked once, with the address of the link the dialog was made for.</summary>
    [Fact]
    public void It_is_asked_once_with_the_address_the_dialog_showed()
    {
        string dialog = TextOf(Dialog);

        Regex.Count(dialog, @"\.OpenAsync\(").ShouldBe(1);
        dialog.ShouldContain(".OpenAsync(link.Address, ", Case.Sensitive);
    }

    [GeneratedRegex(@"\bLinkOpener\b")]
    private static partial Regex LinksProperty();

    private static string TextOf(string file) => File.ReadAllText(RepositoryRoot.Combine(file.Split('/')));

    private static string[] FilesWith(Regex word, string project = "") =>
    [
        .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", project), "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".xaml", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal))
            .Where(file => word.IsMatch(File.ReadAllText(RepositoryRoot.Combine(file.Split('/')))))
            .Order(StringComparer.Ordinal),
    ];
}
