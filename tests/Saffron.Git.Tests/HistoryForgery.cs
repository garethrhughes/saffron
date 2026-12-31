using System.Buffers.Binary;
using System.Text;

namespace Saffron.Git.Tests;

/// <summary>Feature 0057: the files of a repository that make git take a commit for having other parents than it has. A command outside the sandbox can write each of them.</summary>
internal static class HistoryForgery
{
    public const string Grafts = "grafts";

    public const string Shallow = "shallow";

    public const string CommitGraph = "commit-graph";

    /// <summary>Gives <paramref name="commit"/> the parent <paramref name="parent"/>, or, as a shallow repository, none. A true commit-graph is there with the grafts.</summary>
    public static void Forge(GitSandbox sandbox, string repository, string by, string commit, string parent)
    {
        string git = Path.Combine(repository, ".git");
        if (by != Shallow)
        {
            // Only what a ref names goes into a commit-graph.
            sandbox.Git(repository, "update-ref", "refs/forged/one", commit);
            sandbox.Git(repository, "update-ref", "refs/forged/two", parent);
            sandbox.Git(repository, "commit-graph", "write", "--reachable");
            sandbox.Git(repository, "update-ref", "-d", "refs/forged/one");
            sandbox.Git(repository, "update-ref", "-d", "refs/forged/two");
        }

        switch (by)
        {
            case Grafts:
                Directory.CreateDirectory(Path.Combine(git, "info"));
                File.WriteAllText(Path.Combine(git, "info", "grafts"), $"{commit} {parent}\n");
                break;
            case Shallow:
                File.WriteAllText(Path.Combine(git, "shallow"), commit + "\n");
                break;
            default:
                ForgeParent(Path.Combine(git, "objects", "info", "commit-graph"), commit, parent);
                break;
        }
    }

    /// <summary>Writes it into a commit-graph file: git doesn't check the file's sum when it reads it.</summary>
    private static void ForgeParent(string path, string commit, string parent)
    {
        byte[] graph = File.ReadAllBytes(path);
        int ids = 0, data = 0;
        for (int at = 8; ids == 0 || data == 0; at += 12)
        {
            int offset = (int)BinaryPrimitives.ReadUInt64BigEndian(graph.AsSpan(at + 4));
            string name = Encoding.ASCII.GetString(graph, at, 4);
            ids = name == "OIDL" ? offset : ids;
            data = name == "CDAT" ? offset : data;
        }

        uint PlaceOf(string id)
        {
            byte[] sought = Convert.FromHexString(id);
            uint place = 0;
            while (!graph.AsSpan(ids + ((int)place * sought.Length), sought.Length).SequenceEqual(sought))
            {
                place++;
            }

            return place;
        }

        const int entry = 36, parentAt = 20;
        BinaryPrimitives.WriteUInt32BigEndian(graph.AsSpan(data + ((int)PlaceOf(commit) * entry) + parentAt), PlaceOf(parent));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllBytes(path, graph);
    }
}
