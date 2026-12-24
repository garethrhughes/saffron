using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Links;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Links;

/// <summary>
/// What "Open the file" hands to GTK's file launcher (feature 0040, AC-10): one plain settings file of the user's own. The launcher itself needs a
/// desktop: it is a manual check.
/// </summary>
public sealed class Gtk4FileOpenerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-opener-").FullName;
    private readonly List<string> _launched = [];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Make(string name)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, "connections: {}\n");
        return path;
    }

    private Gtk4FileOpener Opener(bool opens = true) => new(new StatxFileIdentityReader(), NullLogger<Gtk4FileOpener>.Instance, path =>
    {
        _launched.Add(path);
        return Task.FromResult(opens);
    });

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_plain_settings_file_is_handed_on_as_its_one_path()
    {
        string file = Make("-connections $(x);.yml");

        (await Opener().OpenAsync(file, Token)).ShouldBeTrue();

        _launched.ShouldBe([file]);
    }

    [Fact]
    public async Task A_file_no_program_opens_is_not_opened() => (await Opener(opens: false).OpenAsync(Make("connections.yml"), Token)).ShouldBeFalse();

    [Fact]
    public async Task A_link_a_folder_a_missing_or_another_kind_of_file_and_a_relative_path_are_refused()
    {
        string file = Make("connections.yml");
        string link = Path.Combine(_folder, "link.yml");
        File.CreateSymbolicLink(link, file);
        string folder = Directory.CreateDirectory(Path.Combine(_folder, "folder.yml")).FullName;

        foreach (string path in (string[])[link, folder, Path.Combine(_folder, "none.yml"), Make("run.desktop"), Path.GetRelativePath(Directory.GetCurrentDirectory(), file), string.Empty])
        {
            (await Opener().OpenAsync(path, Token)).ShouldBeFalse(path);
        }

        _launched.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_a_window_nothing_is_opened() =>
        (await new Gtk4FileOpener(new StatxFileIdentityReader(), NullLogger<Gtk4FileOpener>.Instance).OpenAsync(Make("connections.yml"), Token)).ShouldBeFalse();
}
