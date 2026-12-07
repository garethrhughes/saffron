using System.IO.Compression;
using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions.Import;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>
/// Feature 0012, section 2 and AC-2: a <c>.zip</c> or <c>.skill</c> package is extracted into Saffron's own folder only when
/// every entry is a plain file or folder with a name a skill's file may have, within 3a's limits; anything else refuses
/// the whole package before a byte is written.
/// </summary>
public sealed class SkillPackageTests : IDisposable
{
    private const int UnixLink = 0xA000;
    private const int UnixCharDevice = 0x2000;
    private const int UnixPipe = 0x1000;
    private const int UnixFile = 0x8000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "saffron-package-" + Guid.NewGuid().ToString("N"));

    public SkillPackageTests() => Directory.CreateDirectory(_root);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Archive => Path.Combine(_root, "caveman.zip");

    private string Into => Path.Combine(_root, "into");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Zip(params (string Name, string Text, int Mode)[] entries) => ZipBytes([.. entries.Select(entry => (entry.Name, Encoding.UTF8.GetBytes(entry.Text), entry.Mode))]);

    private void ZipBytes(params (string Name, byte[] Bytes, int Mode)[] entries)
    {
        using FileStream file = File.Create(Archive);
        using ZipArchive zip = new(file, ZipArchiveMode.Create);
        foreach ((string name, byte[] bytes, int mode) in entries)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            if (mode != 0)
            {
                entry.ExternalAttributes = (mode | 0x1A4) << 16;
            }

            using Stream stream = entry.Open();
            stream.Write(bytes);
        }
    }

    private static (string, string, int) Entry(string name, string text = "x\n", int mode = UnixFile) => (name, text, mode);

    private static (string, string, int) Skill(string prefix = "") => Entry(prefix + "SKILL.md", "---\nname: caveman\ndescription: Talk less.\n---\nFew words.\n");

    private async Task<string> RefusedAsync()
    {
        ImportFolderException refused = await Should.ThrowAsync<ImportFolderException>(() => SkillPackage.ExtractAsync(Archive, Into, Token));
        refused.Reason.ShouldBe(ImportRefusal.FolderUnreadable);
        Directory.Exists(Into).ShouldBeFalse();
        return refused.Detail!;
    }

    [Fact]
    public async Task A_package_with_SKILL_md_at_its_top_extracts_with_its_subfolders()
    {
        Zip(Skill(), Entry("references/levels.md", "Lite.\n"), Entry("scripts/count.py", "print(1)\n"));

        ExtractedPackage extracted = await SkillPackage.ExtractAsync(Archive, Into, Token);

        extracted.Folder.ShouldBe(Into);
        File.ReadAllText(Path.Combine(Into, "references", "levels.md")).ShouldBe("Lite.\n");
        File.ReadAllText(Path.Combine(Into, "scripts", "count.py")).ShouldBe("print(1)\n");
    }

    [Fact]
    public async Task A_package_with_one_top_folder_is_that_folder()
    {
        Zip(Entry("caveman/", string.Empty, 0x4000), Skill("caveman/"), Entry("caveman/SOURCE.md"));

        ExtractedPackage extracted = await SkillPackage.ExtractAsync(Archive, Into, Token);

        extracted.Folder.ShouldBe(Path.Combine(Into, "caveman"));
        File.Exists(Path.Combine(extracted.Folder, "SOURCE.md")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_package_with_no_SKILL_md_says_so()
    {
        Zip(Entry("README.md"));

        (await RefusedAsync()).ShouldBe("The package has no SKILL.md at its top or in its one folder.");
    }

    [Fact]
    public async Task Git_folders_reserved_names_and_mac_leftovers_are_left_out()
    {
        Zip(Skill(), Entry(".git/config", "[core]\n\tfsmonitor = touch /tmp/x\n"), Entry("refs/.GIT/HEAD"), Entry(".save-1"), Entry("__MACOSX/._SKILL.md"));

        ExtractedPackage extracted = await SkillPackage.ExtractAsync(Archive, Into, Token);

        Directory.Exists(Path.Combine(Into, ".git")).ShouldBeFalse();
        Directory.Exists(Path.Combine(Into, "refs")).ShouldBeFalse();
        File.Exists(Path.Combine(Into, ".save-1")).ShouldBeFalse();
        Directory.Exists(Path.Combine(Into, "__MACOSX")).ShouldBeFalse();
        extracted.LeftOut.ShouldContain(".git");
    }

    [Theory]
    [InlineData("../evil.md")]
    [InlineData("a/../../evil.md")]
    [InlineData("/etc/evil.md")]
    [InlineData("C:/evil.md")]
    [InlineData("a\\evil.md")]
    [InlineData("a//evil.md")]
    [InlineData("./evil.md")]
    [InlineData("a/b./evil.md")]
    [InlineData("a:b.md")]
    [InlineData("evil\u202Etxt.md")]
    [InlineData("1/2/3/4/5/6/7/8/9/deep.md")]
    public async Task A_name_that_could_leave_the_folder_or_hide_refuses_the_package(string name)
    {
        Zip(Skill(), Entry(name));

        (await RefusedAsync()).ShouldStartWith("The package has a file Saffron won't write:");
    }

    [Fact]
    public async Task A_name_longer_than_255_bytes_refuses_the_package()
    {
        Zip(Skill(), Entry(new string('a', 256) + ".md"));

        (await RefusedAsync()).ShouldStartWith("The package has a file Saffron won't write:");
    }

    [Theory]
    [InlineData(UnixLink)]
    [InlineData(UnixCharDevice)]
    [InlineData(UnixPipe)]
    public async Task A_link_a_device_or_a_pipe_refuses_the_package(int mode)
    {
        Zip(Skill(), Entry("tool", "/etc/passwd", mode));

        (await RefusedAsync()).ShouldBe("The package has a link, a device or a pipe: tool.");
    }

    [Fact]
    public async Task A_name_twice_in_any_case_refuses_the_package()
    {
        Zip(Skill(), Entry("notes.md"), Entry("NOTES.md"));

        (await RefusedAsync()).ShouldBe("The package has NOTES.md twice.");
    }

    [Fact]
    public async Task More_than_200_files_refuse_the_package()
    {
        Zip([Skill(), .. Enumerable.Range(0, 200).Select(index => Entry($"f/{index}.md"))]);

        (await RefusedAsync()).ShouldBe("The package has more than 200 files.");
    }

    [Fact]
    public async Task More_than_1000_entries_refuse_the_package()
    {
        Zip([Skill(), .. Enumerable.Range(0, 1000).Select(index => Entry($"d{index}/", string.Empty, 0x4000))]);

        (await RefusedAsync()).ShouldBe("The package has more than 1000 entries.");
    }

    [Fact]
    public async Task More_than_4_MiB_in_all_refuses_the_package()
    {
        Random random = new(7);
        byte[] Noise()
        {
            byte[] bytes = new byte[1536 * 1024];
            random.NextBytes(bytes);
            return bytes;
        }

        ZipBytes(("SKILL.md", Encoding.UTF8.GetBytes("---\nname: caveman\ndescription: d\n---\nB\n"), UnixFile), ("a.bin", Noise(), UnixFile), ("b.bin", Noise(), UnixFile), ("c.bin", Noise(), UnixFile));

        (await RefusedAsync()).ShouldBe("The package is larger than 4 MiB when unpacked.");
    }

    [Fact]
    public async Task An_entry_that_inflates_more_than_100_times_refuses_the_package()
    {
        ZipBytes(("SKILL.md", Encoding.UTF8.GetBytes("---\nname: caveman\ndescription: d\n---\nB\n"), UnixFile), ("zeros.bin", new byte[2 * 1024 * 1024], UnixFile));

        (await RefusedAsync()).ShouldBe("The package has a file that unpacks to more than 100 times its size: zeros.bin.");
    }

    [Fact]
    public async Task An_entry_longer_than_it_says_refuses_the_package()
    {
        Zip(Skill(), Entry("notes.md", new string('n', 4000)));
        LieAboutSize("notes.md", 10);

        (await RefusedAsync()).ShouldBe("The package is damaged, or not a zip file.");
    }

    [Fact]
    public async Task A_file_that_is_not_a_zip_is_refused()
    {
        File.WriteAllText(Archive, "not a zip");

        (await RefusedAsync()).ShouldBe("The package is damaged, or not a zip file.");
    }

    [Fact]
    public async Task A_package_that_is_a_link_is_refused()
    {
        Zip(Skill());
        string link = Path.Combine(_root, "link.zip");
        File.CreateSymbolicLink(link, Archive);

        ImportFolderException refused = await Should.ThrowAsync<ImportFolderException>(() => SkillPackage.ExtractAsync(link, Into, Token));

        refused.Detail.ShouldBe("The package is gone, is a link, or is larger than 16 MiB.");
    }

    [Fact]
    public async Task A_package_over_16_MiB_is_refused_before_it_is_opened()
    {
        using (FileStream file = File.Create(Archive))
        {
            file.SetLength(16L * 1024 * 1024 + 1);
        }

        (await RefusedAsync()).ShouldBe("The package is gone, is a link, or is larger than 16 MiB.");
    }

    /// <summary>Review 0001, 3e step 2 m-5: an encrypted entry refuses the whole package before a byte is written.</summary>
    [Fact]
    public async Task An_encrypted_entry_refuses_the_package()
    {
        Zip(Skill(), Entry("secret.md"));
        MarkEncrypted("secret.md");

        (await RefusedAsync()).ShouldBe("The package has an encrypted file: secret.md.");
    }

    /// <summary>Review 0001, 3e step 2 m-5: one entry over 4 MiB alone refuses the package.</summary>
    [Fact]
    public async Task One_entry_over_4_MiB_refuses_the_package()
    {
        byte[] noise = new byte[(4 * 1024 * 1024) + 1];
        new Random(11).NextBytes(noise);
        ZipBytes(("SKILL.md", Encoding.UTF8.GetBytes("---\nname: caveman\ndescription: d\n---\nB\n"), UnixFile), ("big.bin", noise, UnixFile));

        (await RefusedAsync()).ShouldBe("The package is larger than 4 MiB when unpacked.");
    }

    /// <summary>Sets the encrypted bit of <paramref name="name"/>'s flags in its local header and its central record.</summary>
    private void MarkEncrypted(string name)
    {
        byte[] bytes = File.ReadAllBytes(Archive);
        byte[] encoded = Encoding.UTF8.GetBytes(name);
        for (int index = 0; index + 46 < bytes.Length; index++)
        {
            uint signature = BitConverter.ToUInt32(bytes, index);
            if (signature == 0x04034b50 && Matches(bytes, index + 30, encoded, BitConverter.ToUInt16(bytes, index + 26)))
            {
                bytes[index + 6] |= 1;
            }
            else if (signature == 0x02014b50 && Matches(bytes, index + 46, encoded, BitConverter.ToUInt16(bytes, index + 28)))
            {
                bytes[index + 8] |= 1;
            }
        }

        File.WriteAllBytes(Archive, bytes);
    }

    /// <summary>Writes a smaller uncompressed size for <paramref name="name"/> into its local header and its central record.</summary>
    private void LieAboutSize(string name, uint size)
    {
        byte[] bytes = File.ReadAllBytes(Archive);
        byte[] encoded = Encoding.UTF8.GetBytes(name);
        for (int index = 0; index + 46 < bytes.Length; index++)
        {
            uint signature = BitConverter.ToUInt32(bytes, index);
            if (signature == 0x04034b50 && Matches(bytes, index + 30, encoded, BitConverter.ToUInt16(bytes, index + 26)))
            {
                BitConverter.GetBytes(size).CopyTo(bytes, index + 22);
            }
            else if (signature == 0x02014b50 && Matches(bytes, index + 46, encoded, BitConverter.ToUInt16(bytes, index + 28)))
            {
                BitConverter.GetBytes(size).CopyTo(bytes, index + 24);
            }
        }

        File.WriteAllBytes(Archive, bytes);
    }

    private static bool Matches(byte[] bytes, int at, byte[] name, int length) =>
        length == name.Length && at + length <= bytes.Length && bytes.AsSpan(at, length).SequenceEqual(name);
}
