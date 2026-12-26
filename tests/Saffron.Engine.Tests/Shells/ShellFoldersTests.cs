using Saffron.Contracts.Shells;
using Saffron.Core.Shells;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Shells;

/// <summary>Feature 0045, AC-2 and AC-2a: what is found of a folder before a shell starts in it.</summary>
public sealed class ShellFoldersTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakeFileIdentityReader _files = new();
    private readonly string _root;

    public ShellFoldersTests() => _root = _temp.Folder("thread");

    public void Dispose() => _temp.Dispose();

    private ShellPlace Look(string? below = null, Func<string, bool>? isOwn = null, FolderId? recorded = null) => ShellFolders.Look(_root, recorded, below, isOwn ?? (_ => false), _files);

    private FolderId IdOf(string path) => new(_files.Read(path)!.Device, _files.Read(path)!.Inode);

    private static void Make(string folder, params string[] names)
    {
        foreach (string name in names)
        {
            Directory.CreateDirectory(Path.Combine(folder, name));
        }
    }

    [Fact]
    public void A_folder_with_nothing_of_gits_has_nothing_to_ask_about()
    {
        Make(_root, "src", "refs");
        Look().ShouldBe(new ShellPlace(_root, IdOf(_root)));
    }

    [Theory]
    [InlineData(".git")]
    [InlineData("HEAD", "objects", "refs")]
    [InlineData("HEAD", "commondir")]
    public void A_repository_in_the_folder_or_that_the_folder_is_is_found(params string[] names)
    {
        Make(_root, names);
        Look().Finding.ShouldBe(ShellFolderFinding.Repository);
    }

    [Fact]
    public void A_git_that_is_a_file_or_a_link_to_nothing_is_found_too()
    {
        File.WriteAllText(Path.Combine(_root, ".git"), "gitdir: elsewhere\n");
        Look().Finding.ShouldBe(ShellFolderFinding.Repository);
        File.Delete(Path.Combine(_root, ".git"));
        File.CreateSymbolicLink(Path.Combine(_root, ".git"), _temp.File("nothing"));
        Look().Finding.ShouldBe(ShellFolderFinding.Repository);
    }

    [Theory]
    [InlineData(".git")]
    [InlineData("HEAD")]
    [InlineData("objects")]
    [InlineData("commondir")]
    public void What_cant_be_read_is_asked_about(string name)
    {
        _files.Unreadable(Path.Combine(_root, name));
        Look().Finding.ShouldBe(ShellFolderFinding.CouldNotTell);
    }

    [Fact]
    public void The_threads_own_repository_isnt_asked_about_and_another_ones_folder_beside_it_is()
    {
        Make(_root, ".git");
        string own = Path.Combine(_root, ".git");
        Look(isOwn: path => path == own).Finding.ShouldBeNull();
        Make(_root, "HEAD", "objects", "refs");
        Look(isOwn: path => path == own).Finding.ShouldBe(ShellFolderFinding.Repository);
    }

    [Fact]
    public void A_folder_below_is_looked_at_with_every_folder_up_to_the_threads()
    {
        Make(_root, "a/b", "a/.git");
        ShellPlace place = Look("a/b");
        (place.Folder, place.Id, place.Finding, place.Found).ShouldBe((Path.Combine(_root, "a/b"), IdOf(Path.Combine(_root, "a/b")), ShellFolderFinding.Repository, IdOf(Path.Combine(_root, "a/.git"))));
    }

    [Theory]
    [InlineData("gone", ShellRefusal.FolderGone)]
    [InlineData("a/gone", ShellRefusal.FolderGone)]
    [InlineData("link", ShellRefusal.FolderChanged)]
    [InlineData("link/in", ShellRefusal.FolderChanged)]
    [InlineData("file", ShellRefusal.FolderChanged)]
    [InlineData("../other", ShellRefusal.FolderChanged)]
    public void A_folder_that_is_gone_a_link_or_outside_gives_none(string below, ShellRefusal reason)
    {
        Make(_root, "a");
        Make(_temp.Folder("other"), "in");
        File.WriteAllText(Path.Combine(_root, "file"), string.Empty);
        Directory.CreateSymbolicLink(Path.Combine(_root, "link"), _temp.File("other"));
        Look(below).Refusal.ShouldBe(reason);
    }

    [Fact]
    public void A_folder_that_isnt_the_one_recorded_gives_none()
    {
        FolderId recorded = IdOf(_root);
        Look(recorded: recorded).Refusal.ShouldBeNull();
        _files.Replace(_root);
        Look(recorded: recorded).Refusal.ShouldBe(ShellRefusal.FolderChanged);
    }

    [Theory]
    [InlineData("gitdir: {own}\n", true)]
    [InlineData("gitdir: ../own\n", true)]
    [InlineData("gitdir: {other}\n", false)]
    [InlineData("gitdir: {own}\nmore\n", false)]
    [InlineData("{own}", false)]
    public void A_git_file_leads_to_the_threads_own_only_when_it_names_it(string text, bool leads)
    {
        string own = _temp.Folder("own");
        string link = Path.Combine(_root, ".git");
        File.WriteAllText(link, text.Replace("{own}", own, StringComparison.Ordinal).Replace("{other}", _temp.Folder("other"), StringComparison.Ordinal));
        ShellFolders.Leads(link, own, _files).ShouldBe(leads);
        ShellFolders.Leads(link, gitDirectory: null, _files).ShouldBeFalse();
    }

    [Fact]
    public void A_git_folder_leads_to_the_threads_own_only_when_it_is_it_and_a_link_never_does()
    {
        Make(_root, ".git");
        string git = Path.Combine(_root, ".git");
        ShellFolders.Leads(git, git, _files).ShouldBeTrue();
        ShellFolders.Leads(git, _temp.Folder("other"), _files).ShouldBeFalse();
        Directory.CreateSymbolicLink(Path.Combine(_root, "link"), git);
        ShellFolders.Leads(Path.Combine(_root, "link"), git, _files).ShouldBeFalse();
    }
}
