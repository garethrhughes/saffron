using System.Text;

namespace Saffron.Terminal;

/// <summary>
/// What waits to be written to a shell (feature 0045, AC-7a): the user's keys and pastes in their order, and beside them the engine's answers, so that a program which asks and never reads can't grow
/// them or hold a key back. Each piece is written whole, never with another inside it. For the shell's own thread.
/// </summary>
internal sealed class OutQueue
{
    /// <summary>Answers past this are dropped. Keys never are.</summary>
    public const int MostAnswerBytes = 64 * 1024;

    /// <summary>With more than this waiting, the mouse, the wheel and focus aren't told: the program isn't reading, and they say nothing later.</summary>
    private const int MostBeforeReportsGo = 64 * 1024;

    private readonly Queue<Piece> _given = new();
    private readonly Queue<Piece> _answers = new();
    private Piece? _writing;
    private int _written;
    private int _answerBytes;
    private long _givenBytes;

    /// <summary>The characters of pastes that wait, one that is partly written whole.</summary>
    public int PasteCharacters { get; private set; }

    public bool IsEmpty => _writing is null && _given.Count == 0 && _answers.Count == 0;

    public bool TakesReports => _givenBytes < MostBeforeReportsGo;

    /// <summary>The rest of the piece being written, or the next one's; empty when nothing waits.</summary>
    public ReadOnlySpan<byte> Next
    {
        get
        {
            if (_writing is null)
            {
                if (!_answers.TryDequeue(out _writing) && !_given.TryDequeue(out _writing))
                {
                    return [];
                }

                _written = 0;
            }

            return _writing.Bytes.AsSpan(_written);
        }
    }

    /// <summary>The group of the only program the piece in <see cref="Next"/> is for; null when it is for whichever has the terminal.</summary>
    public int? NextIsFor => Next.IsEmpty ? null : _writing?.OnlyFor;

    /// <summary>Lets go of what is left of the piece in <see cref="Next"/>.</summary>
    public void Skip() => Wrote(Next.Length);

    public void Give(string text, int pasteCharacters = 0, int? onlyFor = null)
    {
        if (text.Length > 0)
        {
            Piece piece = new(Encoding.UTF8.GetBytes(text), pasteCharacters, IsAnswer: false, onlyFor);
            _given.Enqueue(piece);
            _givenBytes += piece.Bytes.Length;
            PasteCharacters += pasteCharacters;
        }
    }

    public void Answer(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > 0 && _answerBytes + bytes.Length <= MostAnswerBytes)
        {
            _answers.Enqueue(new Piece(bytes, 0, IsAnswer: true));
            _answerBytes += bytes.Length;
        }
    }

    public void Wrote(int bytes)
    {
        _written += bytes;
        if (_writing is not { } piece || _written < piece.Bytes.Length)
        {
            return;
        }

        _writing = null;
        PasteCharacters -= piece.PasteCharacters;
        if (piece.IsAnswer)
        {
            _answerBytes -= piece.Bytes.Length;
        }
        else
        {
            _givenBytes -= piece.Bytes.Length;
        }
    }

    public void Clear()
    {
        _given.Clear();
        _answers.Clear();
        _writing = null;
        _answerBytes = 0;
        _givenBytes = 0;
        PasteCharacters = 0;
    }

    private sealed record Piece(byte[] Bytes, int PasteCharacters, bool IsAnswer, int? OnlyFor = null);
}
