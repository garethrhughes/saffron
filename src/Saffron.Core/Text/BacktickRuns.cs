namespace Saffron.Core.Text;

/// <summary>
/// Finds the run of backticks that closes a code span. The runs are listed once and each list is only read forwards, so a
/// text full of runs that never close costs no more than its length (feature 0041, AC-4).
/// </summary>
internal sealed class BacktickRuns(string text, StepCount steps)
{
    private Dictionary<int, Queue<int>>? _byLength;

    /// <summary>The start of the next run of exactly <paramref name="length"/> backticks after <paramref name="after"/>, or -1. Asked for in rising order.</summary>
    public int Close(int after, int length)
    {
        _byLength ??= List();
        if (!_byLength.TryGetValue(length, out Queue<int>? starts))
        {
            return -1;
        }

        while (starts.Count > 0 && starts.Peek() <= after)
        {
            starts.Dequeue();
            steps.Add();
        }

        return starts.Count > 0 ? starts.Peek() : -1;
    }

    /// <summary>How many times the character at <paramref name="start"/> is repeated from there on.</summary>
    public static int Run(string text, int start)
    {
        int end = start + 1;
        while (end < text.Length && text[end] == text[start])
        {
            end++;
        }

        return end - start;
    }

    private Dictionary<int, Queue<int>> List()
    {
        steps.Add(text.Length);
        Dictionary<int, Queue<int>> byLength = [];
        int position = 0;
        while (text.IndexOf('`', position) is >= 0 and int start)
        {
            int length = Run(text, start);
            if (!byLength.TryGetValue(length, out Queue<int>? starts))
            {
                byLength.Add(length, starts = new Queue<int>());
            }

            starts.Enqueue(start);
            position = start + length;
        }

        return byLength;
    }
}
