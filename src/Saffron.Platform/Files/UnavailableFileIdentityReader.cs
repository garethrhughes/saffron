using Saffron.Core.Diagnostics;

namespace Saffron.Platform.Files;

/// <summary>
/// The file identity reader on a platform that has none yet (Windows and macOS until slice 9; D-16). Every
/// pinning check then fails closed with <c>refused_unsupported_platform</c>, as the secret store stubs do.
/// </summary>
public sealed class UnavailableFileIdentityReader : IFileIdentityReader
{
    public bool IsSupported => false;

    public uint CurrentUserId => uint.MaxValue;

    public FileIdentity? Read(string path) => null;

    /// <summary>Nothing can be read here, so nothing is known to be absent either: every check that asks refuses.</summary>
    public FileLookup Lookup(string path) => new(null, IsAbsent: false);

    public bool IsPrivateGroup(uint groupId) => false;

    /// <summary>Nothing is opened where nothing can be checked: the file view refuses every file.</summary>
    public FileOpening OpenRegularFile(string root, string relative) => FileOpening.Refused(FileOpenRefusal.NotRegular);

    public FileOpening OpenWithoutLinks(string root, string relative) => FileOpening.Refused(FileOpenRefusal.NotRegular);
}
