using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Git;

/// <summary>ADR 0081, point 11: whether a repository's settings, read as text, may put its references outside its git folder.</summary>
public sealed class ReferenceStorageTests
{
    [Theory]
    [InlineData("[extensions]\n\trefStorage = files:///srv/refs\n")]
    [InlineData("[extensions]\n\trefstorage = reftable://../refs\n")]
    [InlineData("[EXTENSIONS]\nREFSTORAGE=files://refs")]
    // Each is one git reads and a reader of plain lines would pass over.
    [InlineData("[extensions] refStorage = files://refs\n")]
    [InlineData("[extensions]refStorage = files://refs\n")]
    [InlineData("[core]\n\tbare = false\n[extensions]\n\trefStorage = \"files:///srv/refs\"\n")]
    [InlineData("[extensions]\n\trefStorage = files\\\n:///srv/refs\n")]
    [InlineData("[extensions]\n\trefStorage = \"files\"://refs\n")]
    [InlineData("[extensions]\n\trefStorage = files\n\trefStorage = files://refs\n")]
    [InlineData("[extensions]\r\n\trefStorage = files://refs\r\n")]
    [InlineData("[extensions]\n\trefStorage = files\r://refs\n")]
    [InlineData("\uFEFF[extensions] refStorage = files://refs\n")]
    [InlineData("[core] ; ]\n[extensions] [extensions]\trefStorage = files://refs\n")]
    [InlineData("[remote \"a]\\\"b\"]refStorage = files://refs\n")]
    [InlineData("[core]\n\tbare = false\n\n \r\n\trefStorage = files://refs\n")]
    // Not known to be in the git folder.
    [InlineData("[extensions]\n\trefStorage = other\n")]
    [InlineData("[extensions]\n\trefStorage = Files\n")]
    [InlineData("[extensions]\n\trefStorage\n")]
    [InlineData("[extensions]\n\trefStorage =\n")]
    public void Any_value_that_is_not_plainly_a_formats_name_may_be_elsewhere(string config) => ReferenceStorage.IsElsewhere(config).ShouldBeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("[core]\n\trepositoryformatversion = 0\n[remote \"origin\"]\n\turl = https://h/r.git\n")]
    [InlineData("[extensions]\n\trefStorage = reftable\n")]
    [InlineData("[extensions]\r\n\trefstorage = files\r\n")]
    [InlineData("[extensions] refStorage=reftable")]
    [InlineData("[extensions]\n\trefStorage = files # as it was\n")]
    // The word in a name is no key.
    [InlineData("[branch \"refstorage\"]\n\tremote = origin\n\tmerge = refs/heads/refstorage\n")]
    [InlineData("[branch \"fix/refStorage-uri\"]\n\tmerge = refs/heads/fix/refStorage-uri\n")]
    [InlineData("[remote \"origin\"]\n\turl = git@h:refstorage/refstorage.git\n")]
    [InlineData("# refStorage was files\n[core]\n\tbare = false ; refStorage = other\n")]
    [InlineData("[branch \"main\"]\n\tdescription = Move refStorage to reftable\\n refStorage = files://x\\n\n")]
    [InlineData("[alias]\n\tr = \"!git config refstorage\"\n\ts = \"!f() { a[1] refStorage; }; f\"\n")]
    [InlineData("[branch \"a] refStorage\"]\n\tmerge = refs/heads/b\n")]
    [InlineData("[x]\n\trefstorageformat = a\n\tmy-refstorage = b\n")]
    public void An_ordinary_repositorys_are_in_its_git_folder(string config) => ReferenceStorage.IsElsewhere(config).ShouldBeFalse();
}
