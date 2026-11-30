namespace Saffron.Core.Diagnostics;

/// <summary>Where Saffron keeps its own files on this machine (proposal 0001, section 7).</summary>
public interface IAppPaths
{
    /// <summary>The app-data folder: the database, blobs and logs live under it.</summary>
    string DataDirectory { get; }
}
