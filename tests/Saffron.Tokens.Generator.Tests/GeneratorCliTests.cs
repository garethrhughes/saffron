using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Tokens.Generator.Tests;

public sealed class GeneratorCliTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("saffron-tokens-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Writes_the_four_files_into_the_output_directory()
    {
        using StringWriter output = new();

        int exitCode = GeneratorCli.Run([DesignTokensCss.FilePath, _directory], output);

        exitCode.ShouldBe(0);
        Directory.GetFiles(_directory).Length.ShouldBe(4);
    }

    [Fact]
    public void Leaves_a_file_alone_when_its_content_has_not_changed()
    {
        using StringWriter output = new();
        GeneratorCli.Run([DesignTokensCss.FilePath, _directory], output);
        string palette = Path.Combine(_directory, "SaffronPalette.g.cs");
        DateTime written = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(palette, written);

        GeneratorCli.Run([DesignTokensCss.FilePath, _directory], output);

        File.GetLastWriteTimeUtc(palette).ShouldBe(written);
    }

    [Fact]
    public void Rewrites_a_file_that_was_edited_by_hand()
    {
        using StringWriter output = new();
        GeneratorCli.Run([DesignTokensCss.FilePath, _directory], output);
        string palette = Path.Combine(_directory, "SaffronPalette.g.cs");
        string generated = File.ReadAllText(palette);
        File.WriteAllText(palette, generated.Replace("0x28, 0x2c, 0x34", "0x00, 0x00, 0x00", StringComparison.Ordinal));

        GeneratorCli.Run([DesignTokensCss.FilePath, _directory], output);

        File.ReadAllText(palette).ShouldBe(generated);
    }

    [Fact]
    public void Removes_a_generated_file_that_no_theme_produces_any_more()
    {
        using StringWriter output = new();
        string stale = Path.Combine(_directory, "Theme.Retired.g.cs");
        File.WriteAllText(stale, "// retired");

        GeneratorCli.Run([DesignTokensCss.FilePath, _directory], output);

        File.Exists(stale).ShouldBeFalse();
    }

    [Fact]
    public void Fails_with_a_message_and_writes_nothing_when_the_css_is_invalid()
    {
        using StringWriter output = new();
        string css = Path.Combine(_directory, "broken.css");
        string target = Path.Combine(_directory, "out");
        File.WriteAllText(css, ".dr { --surface:red; }");

        int exitCode = GeneratorCli.Run([css, target], output);

        exitCode.ShouldBe(1);
        output.ToString().ShouldContain("red");
        Directory.Exists(target).ShouldBeFalse();
    }

    [Fact]
    public void Fails_with_usage_when_arguments_are_missing()
    {
        using StringWriter output = new();

        GeneratorCli.Run([DesignTokensCss.FilePath], output).ShouldBe(2);
        output.ToString().ShouldContain("usage");
    }
}
