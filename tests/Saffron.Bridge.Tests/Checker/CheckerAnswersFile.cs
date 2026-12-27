using System.Text.Json.Nodes;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Every asking of a run as it ends, one JSON line each (feature 0046, AC-20), so that what was paid for isn't lost when the run is: the first line
/// says what was asked with what. The file is the user's alone, and is made before the first call, so a folder that can't be written to costs none.
/// </summary>
internal sealed class CheckerAnswersFile : IDisposable
{
    public const string FileName = "answers.jsonl";

    private readonly Lock _gate = new();
    private readonly StreamWriter _lines;
    private readonly Func<string, string> _clean;

    /// <param name="clean">Takes the token out of a line.</param>
    public CheckerAnswersFile(string path, CheckerRunSource source, int runs, Func<string, string> clean)
    {
        _clean = clean;
        _lines = new StreamWriter(new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        }))
        { AutoFlush = true };
        Write(new JsonObject
        {
            ["program"] = source.RuntimeVersion,
            ["sha256"] = source.Sha256,
            ["commit"] = source.Commit,
            ["instructions"] = CheckerReport.InstructionsId,
            ["cases"] = source.CasesId,
            ["rounds"] = runs,
            ["askedFor"] = source.Model,
            ["quickLook"] = CheckerSelection.IsQuickLook(runs, source.Quick),
        });
    }

    /// <summary>A line couldn't be written: the report says so, and the run goes on.</summary>
    public bool IsIncomplete { get; private set; }

    public void Add(CheckerResult result) => Write(new JsonObject
    {
        ["case"] = result.Case.Id,
        ["round"] = result.Run,
        ["asking"] = result.Before.Count + 1,
        ["mark"] = result.Mark.ToString(),
        ["text"] = result.Words,
        ["code"] = result.Reply.FailureCode,
        ["model"] = result.Reply.Model,
        ["milliseconds"] = (long)result.Took.TotalMilliseconds,
        ["tokensIn"] = result.Reply.Usage is { } usage ? usage.InputTokens + usage.CacheWriteTokens + usage.CacheReadTokens : null,
        ["tokensOut"] = result.Reply.Usage?.OutputTokens,
    });

    public void Dispose() => _lines.Dispose();

    private void Write(JsonObject line)
    {
        lock (_gate)
        {
            try
            {
                _lines.WriteLine(_clean(line.ToJsonString()));
            }
            catch (IOException)
            {
                IsIncomplete = true;
            }
        }
    }
}
