using System.Globalization;
using System.Text;

namespace Saffron.Core.Commands;

/// <summary>
/// A command's output as it arrives (proposal 0002, section 2): what is kept for the thread's record, up to
/// <see cref="KeptCharacters"/>, and what the model is sent, the whole text with its middle cut once it passes
/// <see cref="ModelCharacters"/>. One reader appends, and it can be read meanwhile: a stopped command's record is what it had printed (feature 0044).
/// </summary>
public sealed class CommandOutput
{
    /// <summary>The most characters the model is sent before the middle is cut (as Bash's 30,000).</summary>
    public const int ModelCharacters = 30_000;

    /// <summary>
    /// The most characters kept for the record, as many as a tool result's blob holds bytes (4 MiB). Output of characters
    /// wider than a byte is cut again by the blob at its byte limit; either cut marks the record truncated (review m2).
    /// </summary>
    public const int KeptCharacters = 4 * 1024 * 1024;

    private const int Half = ModelCharacters / 2;

    private readonly Lock _gate = new();
    private readonly StringBuilder _kept = new();
    private readonly char[] _tail = new char[Half];
    private long _total;
    private long _lines;
    private int _tailStart;
    private int _tailCount;

    /// <summary>Every character that arrived, kept or not.</summary>
    public long TotalCharacters
    {
        get
        {
            lock (_gate)
            {
                return _total;
            }
        }
    }

    /// <summary>More arrived than <see cref="KeptCharacters"/>: the record holds the start only.</summary>
    public bool Truncated => TotalCharacters > KeptCharacters;

    public void Append(ReadOnlySpan<char> text)
    {
        lock (_gate)
        {
            foreach (char c in text)
            {
                if (c == '\n')
                {
                    _lines++;
                }

                if (_kept.Length < KeptCharacters)
                {
                    _kept.Append(c);
                }

                _tail[(_tailStart + _tailCount) % Half] = c;
                if (_tailCount < Half)
                {
                    _tailCount++;
                }
                else
                {
                    _tailStart = (_tailStart + 1) % Half;
                }

                _total++;
            }
        }
    }

    /// <summary>What the thread keeps: the output up to <see cref="KeptCharacters"/>.</summary>
    public string Kept()
    {
        lock (_gate)
        {
            return _kept.ToString();
        }
    }

    /// <summary>
    /// What the model is sent: the whole output when it fits in <see cref="ModelCharacters"/>, else its first and last
    /// halves with a line that says how many lines were cut between them (S10's <c>run_server.py</c>). A trailing line end
    /// is dropped, as Bash's is.
    /// </summary>
    public string ForModel()
    {
        lock (_gate)
        {
            if (_total <= ModelCharacters)
            {
                return _kept.ToString().TrimEnd('\n');
            }

            string head = _kept.ToString(0, Half);
            StringBuilder tail = new(Half);
            for (int index = 0; index < _tailCount; index++)
            {
                tail.Append(_tail[(_tailStart + index) % Half]);
            }

            long cutLines = Math.Max(0, _lines - Count(head) - Count(tail.ToString()));
            return head + string.Create(CultureInfo.InvariantCulture, $"\n... [{cutLines} lines cut] ...\n") + tail.ToString().TrimEnd('\n');
        }
    }

    private static long Count(string text) => text.AsSpan().Count('\n');
}
