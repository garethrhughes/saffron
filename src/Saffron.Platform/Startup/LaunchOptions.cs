namespace Saffron.Platform.Startup;

/// <summary>
/// What the command line asks of this launch. Parsed once by a head's <c>Main</c>; nothing else reads the
/// command line or the environment.
/// </summary>
/// <param name="Theme">A theme name from tokens.css ("dark", "light", "flexoki-dark"), or null for the default.</param>
/// <param name="FidelityOutputDirectory">
/// When set, a build with the fidelity hooks writes its element boxes there and exits (ADR 0015).
/// </param>
/// <param name="FidelityFixture">The frame whose example content the fidelity run shows, such as "Main".</param>
public sealed record LaunchOptions(string? Theme = null, string? FidelityOutputDirectory = null, string? FidelityFixture = null)
{
    public const string ThemeOption = "--theme";
    public const string FidelityOutputOption = "--fidelity-out";
    public const string FidelityFixtureOption = "--fidelity-fixture";

    public const string Usage = "usage: saffron [--theme dark|light|flexoki-dark] [--fidelity-out <directory> [--fidelity-fixture <frame>]]";

    /// <summary>Parses <paramref name="args"/>, or returns null with <paramref name="error"/> saying what is wrong.</summary>
    public static LaunchOptions? Parse(IReadOnlyList<string> args, out string? error)
    {
        LaunchOptions options = new();
        for (int index = 0; index < args.Count; index += 2)
        {
            string name = args[index];
            if (index + 1 >= args.Count)
            {
                error = $"{name} needs a value.";
                return null;
            }

            string value = args[index + 1];
            switch (name)
            {
                case ThemeOption:
                    options = options with { Theme = value };
                    break;
                case FidelityOutputOption:
                    options = options with { FidelityOutputDirectory = value };
                    break;
                case FidelityFixtureOption:
                    options = options with { FidelityFixture = value };
                    break;
                default:
                    error = $"Unknown option {name}.";
                    return null;
            }
        }

        if (options.FidelityFixture is not null && options.FidelityOutputDirectory is null)
        {
            error = $"{FidelityFixtureOption} needs {FidelityOutputOption}.";
            return null;
        }

        error = null;
        return options;
    }
}
