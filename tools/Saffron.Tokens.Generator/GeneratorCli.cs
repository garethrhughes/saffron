namespace Saffron.Tokens.Generator;

/// <summary>
/// <c>Saffron.Tokens.Generator &lt;tokens.css&gt; &lt;output directory&gt;</c>. The output directory holds
/// generated files only: a file there that this run did not produce is removed, and a file whose content is
/// already right is left untouched so incremental builds stay incremental.
/// </summary>
public static class GeneratorCli
{
    private const int Success = 0;
    private const int InvalidInput = 1;
    private const int UsageError = 2;

    public static int Run(IReadOnlyList<string> args, TextWriter output)
    {
        if (args.Count != 2)
        {
            output.WriteLine("usage: Saffron.Tokens.Generator <tokens.css> <output directory>");
            return UsageError;
        }

        IReadOnlyDictionary<string, string> files;
        try
        {
            files = TokenGenerator.Generate(File.ReadAllText(args[0]));
        }
        catch (Exception exception) when (exception is TokensFormatException or IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"{args[0]}: error SAFFRON0001: {exception.Message}");
            return InvalidInput;
        }

        string directory = args[1];
        Directory.CreateDirectory(directory);
        foreach (string stale in Directory.GetFiles(directory).Where(path => !files.ContainsKey(Path.GetFileName(path))))
        {
            File.Delete(stale);
            output.WriteLine($"removed {Path.GetFileName(stale)}");
        }

        foreach ((string name, string content) in files)
        {
            string path = Path.Combine(directory, name);
            if (File.Exists(path) && File.ReadAllText(path) == content)
            {
                continue;
            }

            File.WriteAllText(path, content);
            output.WriteLine($"wrote {name}");
        }

        return Success;
    }
}
