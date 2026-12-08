namespace Saffron.Core.Commands;

/// <summary>
/// The last characters of a command's output as it arrives (feature 0016, section 6): a run step's <c>output</c> is the
/// last 64 KiB of what it printed, counted in UTF-16 characters, never starting with half of a surrogate pair. Not
/// thread-safe: one reader appends. Its text is the user's (confidential): never logged.
/// </summary>
public sealed class OutputTail
{
    /// <summary>What a run step keeps: 64 Ki characters, as 4a's cut of one value (feature 0013, section 4.3).</summary>
    public const int RunStepCharacters = 64 * 1024;

    private readonly char[] _ring;
    private int _start;
    private int _count;

    public OutputTail(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _ring = new char[capacity];
    }

    public void Append(ReadOnlySpan<char> text)
    {
        foreach (char character in text)
        {
            _ring[(_start + _count) % _ring.Length] = character;
            if (_count < _ring.Length)
            {
                _count++;
            }
            else
            {
                _start = (_start + 1) % _ring.Length;
            }
        }
    }

    /// <summary>The characters kept, in order; a low surrogate whose high half was cut off is dropped.</summary>
    public override string ToString()
    {
        char[] kept = new char[_count];
        for (int index = 0; index < _count; index++)
        {
            kept[index] = _ring[(_start + index) % _ring.Length];
        }

        int from = _count > 0 && char.IsLowSurrogate(kept[0]) ? 1 : 0;
        return new string(kept, from, _count - from);
    }
}
