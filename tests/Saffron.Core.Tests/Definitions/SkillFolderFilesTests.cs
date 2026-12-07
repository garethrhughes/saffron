using Saffron.Core.Definitions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Infosec review of slice 3e, the info findings: the names a skill's file may have, checked before a path is made.</summary>
public sealed class SkillFolderFilesTests
{
    private const string Folder = "/home/someone/.saffron/skills/caveman";

    [Fact]
    public void A_name_of_255_bytes_is_accepted()
    {
        SkillFolderFiles.Resolve(Folder, new string('a', 255)).ShouldBe(Folder + "/" + new string('a', 255));
    }

    [Fact]
    public void A_name_longer_than_255_bytes_in_UTF_8_is_refused_though_it_has_fewer_characters()
    {
        SkillFolderFiles.Resolve(Folder, new string('€', 100)).ShouldBeNull();
    }

    [Theory]
    [InlineData("SKILL.md.")]
    [InlineData("SKILL.md ")]
    [InlineData("SKILL.md:x")]
    [InlineData("references./levels.md")]
    [InlineData(".git/config")]
    [InlineData("references/.GIT/config")]
    public void A_name_another_file_system_could_read_as_another_file_is_refused(string relative)
    {
        SkillFolderFiles.Resolve(Folder, relative).ShouldBeNull();
    }

    [Theory]
    [InlineData("SKILL.md", true)]
    [InlineData("references/SKILL.md", false)]
    [InlineData("SOURCE.md", false)]
    public void The_skills_own_file_is_found_by_its_full_path(string relative, bool main)
    {
        SkillFolderFiles.IsSkillFile(Folder, SkillFolderFiles.Resolve(Folder, relative)!).ShouldBe(main);
    }
}
