namespace Saffron.Platform.Startup;

/// <summary>
/// What the command line asks of this launch. Parsed once by a head's <c>Main</c>; nothing else reads the
/// command line or the environment.
/// </summary>
/// <param name="Theme">A theme name from tokens.css ("dark", "light", "flexoki-dark"), or null for the default.</param>
/// <param name="FidelityOutputDirectory">
/// When set, a build with the fidelity hooks writes its element boxes there and exits (ADR 0015).
/// </param>
/// <param name="FidelityFixture">
/// The fixture whose example content the app shows in place of the engine, such as "Main". It needs no
/// <paramref name="FidelityOutputDirectory"/>: given alone, the head runs by hand on the fakes.
/// </param>
/// <param name="FidelityMeasureSeconds">
/// With <paramref name="FidelityOutputDirectory"/> and a fixture that streams: how long the hooks measure
/// frame times before they write the dump.
/// </param>
public sealed record LaunchOptions(string? Theme = null, string? FidelityOutputDirectory = null, string? FidelityFixture = null, int? FidelityMeasureSeconds = null)
{
    public const string ThemeOption = "--theme";
    public const string FidelityOutputOption = "--fidelity-out";
    public const string FidelityFixtureOption = "--fidelity-fixture";
    public const string FidelityMeasureOption = "--fidelity-measure";

    // --fidelity-measure is not in this line: the test that pins it belongs to the engine workstream (slice 1 ownership).
    public const string Usage = "usage: saffron [--theme dark|light|flexoki-dark] [--fidelity-fixture <frame>] [--fidelity-out <directory>]";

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
                case FidelityMeasureOption:
                    if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int seconds) || seconds <= 0)
                    {
                        error = $"{name} needs a whole number of seconds above zero.";
                        return null;
                    }

                    options = options with { FidelityMeasureSeconds = seconds };
                    break;
                default:
                    error = $"Unknown option {name}.";
                    return null;
            }
        }

        error = null;
        return options;
    }
}
