using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// The messages in a stream of server-sent events, one at a time, each and all of them bounded (feature 0042, AC-8). What an event is called, its number and when
/// to come again are passed over: nothing is resumed.
/// </summary>
internal sealed class EventReader(Stream stream)
{
    private const byte LineFeed = (byte)'\n';
    private const byte Return = (byte)'\r';

    private readonly byte[] _read = new byte[16 * 1024];
    private int _at;
    private int _end;
    private long _bytes;
    private int _events;
    private bool _afterReturn;
    private bool _begun;

    /// <summary>The text of the next message; null once there is no more. An event the stream ends in is none.</summary>
    /// <exception cref="MessageTooLargeException">One of the limits was passed.</exception>
    public async Task<byte[]?> NextAsync(CancellationToken cancellationToken)
    {
        MemoryStream data = new();
        bool hasData = false;
        bool isMessage = true;
        while (await LineAsync(ConnectionLimits.MessageBytes - data.Length, cancellationToken).ConfigureAwait(false) is byte[] line)
        {
            if (line.Length == 0)
            {
                if (++_events > ConnectionLimits.AnswerEvents)
                {
                    throw new MessageTooLargeException();
                }

                if (hasData && isMessage)
                {
                    return data.ToArray();
                }

                (hasData, isMessage) = (false, true);
                data.SetLength(0);
                continue;
            }

            int colon = Array.IndexOf(line, (byte)':');
            ReadOnlySpan<byte> field = colon < 0 ? line : line.AsSpan(0, colon);
            ReadOnlySpan<byte> value = colon < 0 ? [] : line.AsSpan(colon + 1);
            value = value is [(byte)' ', ..] ? value[1..] : value;
            if (field.SequenceEqual("data"u8))
            {
                if (hasData)
                {
                    data.WriteByte(LineFeed);
                }

                data.Write(value);
                hasData = true;
            }
            else if (field.SequenceEqual("event"u8))
            {
                isMessage = value.IsEmpty || value.SequenceEqual("message"u8);
            }
        }

        return null;
    }

    /// <summary>The next line without its end; null when the stream is over, whatever it ended in.</summary>
    private async Task<byte[]?> LineAsync(long most, CancellationToken cancellationToken)
    {
        MemoryStream line = new();
        while (true)
        {
            if (_at == _end)
            {
                (_at, _end) = (0, await stream.ReadAsync(_read, cancellationToken).ConfigureAwait(false));
                if (_end == 0)
                {
                    return null;
                }

                _bytes += _end;
                if (_bytes > ConnectionLimits.AnswerBytes)
                {
                    throw new MessageTooLargeException();
                }
            }

            if (_afterReturn && _read[_at] == LineFeed)
            {
                // The second half of one line's end.
                _at++;
                _afterReturn = false;
                continue;
            }

            _afterReturn = false;
            int length = _read.AsSpan(_at, _end - _at).IndexOfAny(LineFeed, Return);
            bool isWhole = length >= 0;
            line.Write(_read, _at, isWhole ? length : _end - _at);
            _at = isWhole ? _at + length : _end;
            if (line.Length > most)
            {
                throw new MessageTooLargeException();
            }

            if (isWhole)
            {
                _afterReturn = _read[_at++] == Return;
                byte[] whole = line.ToArray();
                bool isFirst = !_begun;
                _begun = true;
                return isFirst && whole is [0xEF, 0xBB, 0xBF, ..] ? whole[3..] : whole;
            }
        }
    }
}
