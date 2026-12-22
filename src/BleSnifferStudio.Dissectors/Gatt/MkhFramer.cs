// Framer of the ASCII hub protocol: messages `T` + 2 hex digits (payload length) + command + payload + `W`.
//
// A message may be split over several 20 byte writes or notifications, several messages may share one value, and
// characters in front of a `T` are discarded (a single ACK byte is such a character). Controller messages have a one
// character command, hub messages a two character one (`7` followed by the command they answer). The length field
// counts payload characters only. There is no checksum, so every character is validated while the message grows; the
// first character that cannot belong to a message drops it and the framer resynchronises on the next `T`.

using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// Creates framers for the write characteristic (controller messages) and the notify characteristic (hub messages).
/// </summary>
public sealed class MkhFramer : IValueFramer
{
    /// <summary>
    /// Characteristic the controller writes its messages to.
    /// </summary>
    public static readonly Uuid WriteCharacteristic = Uuid.FromShort(0xAE3B);

    /// <summary>
    /// Characteristic the hub notifies its messages on.
    /// </summary>
    public static readonly Uuid NotifyCharacteristic = Uuid.FromShort(0xAE3C);

    /// <inheritdoc />
    public bool Accepts(Uuid characteristic) => characteristic == WriteCharacteristic || characteristic == NotifyCharacteristic;

    /// <inheritdoc />
    public IStreamFramer Create(Uuid characteristic) => new Stream(characteristic == NotifyCharacteristic ? 2 : 1);

    // Largest message: T + LL + 2 command characters + 255 payload characters + W.
    private const int MaxMessage = 3 + 2 + 255 + 1;

    private sealed class Stream(int commandLength) : IStreamFramer
    {
        private readonly byte[] _buffer = new byte[MaxMessage];
        private int _length;
        private int _parts;
        private bool _uncertain;

        public void Reset() => _length = 0;

        public StreamInfo Feed(ReadOnlySpan<byte> value, bool doubtful)
        {
            var restarted = _length > 0 && doubtful;
            if (doubtful)
            {
                _length = 0; // a repetition or a gap: what was buffered may not be continued by this value
            }

            if (_length > 0)
            {
                _parts++;
            }

            var messages = new List<StreamMessage>();
            var discarded = 0;
            foreach (var b in value)
            {
                if (_length == 0)
                {
                    if (b == (byte)'T')
                    {
                        Start(doubtful);
                    }
                    else
                    {
                        discarded++;
                    }

                    continue;
                }

                if (!Accepts(b))
                {
                    discarded += _length + 1; // the buffered start was no message
                    _length = 0;
                    if (b == (byte)'T')
                    {
                        discarded--; // the start of the next message is not discarded
                        Start(doubtful);
                    }

                    continue;
                }

                _buffer[_length++] = b;
                if (Complete())
                {
                    messages.Add(new StreamMessage(_buffer.AsSpan(0, _length).ToArray(), _parts, _uncertain || doubtful));
                    _length = 0;
                }
            }

            _uncertain |= doubtful && _length > 0;
            return new StreamInfo(messages, _length, discarded, restarted);
        }

        private void Start(bool doubtful)
        {
            _buffer[0] = (byte)'T';
            _length = 1;
            _parts = 1;
            _uncertain = doubtful;
        }

        // True when <paramref name="b"/> may follow the characters buffered so far.
        private bool Accepts(byte b)
        {
            var position = _length;
            if (position <= 2)
            {
                return IsHex(b); // payload length
            }

            if (position < 3 + commandLength)
            {
                var first = position == 3;
                return commandLength == 2 && first ? b == (byte)'7' : char.IsAsciiLetterOrDigit((char)b);
            }

            var payloadLength = Convert.ToInt32(System.Text.Encoding.ASCII.GetString(_buffer, 1, 2), 16);
            return position < 3 + commandLength + payloadLength ? IsHex(b) || b is (byte)'+' or (byte)'-' : b == (byte)'W';
        }

        // The message is complete when the closing character arrived.
        private bool Complete() => _length >= 3 + commandLength && _buffer[_length - 1] == (byte)'W' && _length == 4 + commandLength + PayloadLength();

        private int PayloadLength() => Convert.ToInt32(System.Text.Encoding.ASCII.GetString(_buffer, 1, 2), 16);

        private static bool IsHex(byte b) => b is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'F' or >= (byte)'a' and <= (byte)'f';
    }
}
