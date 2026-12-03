using System.Buffers.Binary;
using System.Security.Cryptography;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// The app icon files generated from the designer's SVG (top-bar delta, section 8). They are committed
/// outputs of scripts/assets/generate-linux-icons.py and are never edited by hand. Rendered pixels depend on
/// the librsvg version, so these tests check structure and provenance, not PNG bytes.
/// </summary>
public sealed class IconAssetsTests
{
    private const string ApplicationId = "dev.saffron.app";

    private static readonly int[] Sizes = [16, 22, 24, 32, 48, 64, 128, 256, 512];
    private static readonly string Designer = RepositoryRoot.Combine("docs", "design", "icon", "saffron-icon-dark.svg");
    private static readonly string Theme = RepositoryRoot.Combine("assets", "icons", "hicolor");

    public static TheoryData<int> AllSizes => [.. Sizes];

    [Theory]
    [MemberData(nameof(AllSizes))]
    public void Each_hicolor_size_is_a_png_of_exactly_that_size(int size)
    {
        byte[] png = File.ReadAllBytes(Path.Combine(Theme, $"{size}x{size}", "apps", ApplicationId + ".png"));

        png.AsSpan(0, 8).ToArray().ShouldBe([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)).ShouldBe(size);
        BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)).ShouldBe(size);
    }

    [Fact]
    public void The_theme_holds_exactly_the_generated_files_all_named_after_the_application_id()
    {
        string[] expected = [.. Sizes.Select(size => $"{size}x{size}/apps/{ApplicationId}.png"), "index.theme", $"scalable/apps/{ApplicationId}.svg"];

        Directory.EnumerateFiles(Theme, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Theme, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ShouldBe(expected.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_scalable_icon_and_the_windows_and_mac_head_icon_are_byte_copies_of_the_designers_file()
    {
        byte[] designer = File.ReadAllBytes(Designer);

        File.ReadAllBytes(Path.Combine(Theme, "scalable", "apps", ApplicationId + ".svg")).ShouldBe(designer);
        File.ReadAllBytes(RepositoryRoot.Combine("src", "Saffron.App", "Resources", "AppIcon", "appicon.svg")).ShouldBe(designer);
    }

    [Fact]
    public void The_source_note_names_the_designers_file_by_hash_and_the_tool_that_rendered_it()
    {
        string note = File.ReadAllText(RepositoryRoot.Combine("assets", "icons", "SOURCE.txt"));

        note.ShouldContain("sha256: " + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Designer))));
        note.ShouldContain("tool: GdkPixbuf");
        note.ShouldContain("sizes: " + string.Join(' ', Sizes));
    }

    [Fact]
    public void The_theme_index_lists_a_directory_for_every_size_and_nothing_else()
    {
        string[] directories = [.. File.ReadAllLines(Path.Combine(Theme, "index.theme"))
            .Single(line => line.StartsWith("Directories=", StringComparison.Ordinal))["Directories=".Length..].Split(',')];

        directories.ShouldBe([.. Sizes.Select(size => $"{size}x{size}/apps"), "scalable/apps"]);
    }

    [Fact]
    public void The_linux_head_ships_the_icon_theme_folder_and_never_lets_the_backend_write_a_desktop_entry()
    {
        string project = File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.App.Linux", "Saffron.App.Linux.csproj"));
        string program = File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.App.Linux", "Program.cs"));

        project.ShouldContain(@"<Content Include=""..\..\assets\icons\hicolor\**\*"" Link=""hicolor\%(RecursiveDir)%(Filename)%(Extension)""");
        project.ShouldNotContain("<MauiIcon");
        program.ShouldContain("protected override bool CreateDesktopEntry => false;");
        program.ShouldContain("GLib.Functions.SetPrgname(app.ApplicationId);");
    }

    /// <summary>
    /// ADR 0044: both heads take their application id from the build channel; the icons and the icon script keep the
    /// release's id, and the dev desktop entry installs them under the dev channel's.
    /// </summary>
    [Fact]
    public void The_application_id_comes_from_the_channel_and_the_icon_files_keep_the_releases()
    {
        File.ReadAllText(RepositoryRoot.Combine("Directory.Build.props")).ShouldContain($"<SaffronApplicationId>{ApplicationId}</SaffronApplicationId>");
        File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.App.Linux", "Saffron.App.Linux.csproj"))
            .ShouldContain("<ApplicationId>$(SaffronApplicationId)</ApplicationId>");
        File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.App", "Saffron.App.csproj"))
            .ShouldContain("<ApplicationId>$(SaffronApplicationId)</ApplicationId>");
        foreach (string script in (string[])["install-desktop-entry.sh", "uninstall-desktop-entry.sh"])
        {
            File.ReadAllText(RepositoryRoot.Combine("scripts", "dev", script)).ShouldContain($"ICON_ID=\"{ApplicationId}\"");
        }

        File.ReadAllText(RepositoryRoot.Combine("scripts", "dev", "install-desktop-entry.sh")).ShouldContain($"APPLICATION_ID=\"{ApplicationId}.dev\"");
        File.ReadAllText(RepositoryRoot.Combine("scripts", "assets", "generate-linux-icons.py")).ShouldContain($"APPLICATION_ID = \"{ApplicationId}\"");
    }
}
