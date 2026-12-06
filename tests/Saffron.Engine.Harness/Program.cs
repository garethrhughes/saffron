using Saffron.Engine.Harness;

// saffron-harness: manual checks against the real CLI and a real Secret Service. See README.md beside this file.
// This is the harness's start-up: the one place it reads the process environment.
Func<string, string?> environment = Environment.GetEnvironmentVariable;
if (args.Length == 0)
{
    Console.Error.WriteLine(Usage.Text);
    return 2;
}

string[] rest = args[1..];
switch (args[0])
{
    case "secrets":
        return await SecretsCommand.RunAsync(rest, environment);
    case "probe":
    case "turn":
    case "delete":
    case "threads":
    case "show":
    case "allow-untested":
    case "project-add":
    case "projects":
    case "project-remove":
    case "changes":
    case "import":
        return await EngineCommands.RunAsync(args[0], rest, environment);
    default:
        Console.Error.WriteLine(Usage.Text);
        return 2;
}

internal static class Usage
{
    public const string Text = """
        saffron-harness probe   --data <folder>
        saffron-harness turn    --data <folder> --message <text> [--thread <id>] [--record <file>] [--no-token | --existing-login]
                                [--answers allow|always|deny|stop[N]|quit[N],...] [--note <text>]
        saffron-harness threads --data <folder>
        saffron-harness show    --data <folder> --thread <id>
        saffron-harness turn    --data <folder> --message <text> --project <id> --place worktree|checkout [--base <branch>] [...]
        saffron-harness turn    ... [--agent <name>]   (an agent file from the project's or the home .saffron/, feature 0007)
        saffron-harness delete  --data <folder> --thread <id> [--canary <text>] [--remove]
        saffron-harness allow-untested --data <folder>
        saffron-harness project-add    --data <folder> --folder <path>
        saffron-harness projects       --data <folder>
        saffron-harness project-remove --data <folder> --project <id>
        saffron-harness changes        --data <folder> --thread <id> [--scope round|whole] [--open <number in the list>]
        saffron-harness import         --data <folder> --folder <path> [--project <id>] [--rewrite] [--preview-only]   (feature 0009)
        saffron-harness secrets <get|set|delete> <kind> <id> [--prompt]     (private bus only)

        turn reads the token from CLAUDE_CODE_OAUTH_TOKEN in this terminal's environment, keeps it in memory, and
        never prints or stores it. --no-token starts the CLI with no token at all: it stops at "not logged in"
        after its init, which is enough to see what it loads and what it tries to reach.
        """;
}
