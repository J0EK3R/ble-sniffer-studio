// Serial transport abstraction: the dongle link only sees bytes, so everything above it can be tested with the
// simulated dongle. SerialPortTransport is the thin real adapter (System.IO.Ports) and the only part of the link that
// needs hardware.

using System.IO.Ports;

namespace BleSnifferStudio.Link;

/// <summary>
/// One open serial connection.
/// </summary>
public interface ISerialTransport : IDisposable
{
    /// <summary>
    /// Reads available bytes, waiting up to a short timeout. Returns 0 when nothing arrived; throws when the
    /// port is gone (unplugged dongle, closed port).
    /// </summary>
    int Read(byte[] buffer, int offset, int count);

    /// <summary>
    /// Writes all bytes; throws when the port is gone.
    /// </summary>
    void Write(ReadOnlySpan<byte> data);

    /// <summary>
    /// Closes the port and unblocks a pending <see cref="Read"/>. Idempotent.
    /// </summary>
    void Close();
}

/// <summary>
/// Opens serial ports by name.
/// </summary>
public interface ISerialOpener
{
    /// <summary>
    /// Opens <paramref name="port"/> (for example COM7 or /dev/ttyACM0) with DTR asserted.
    /// </summary>
    ISerialTransport Open(string port);
}

/// <summary>
/// Real USB CDC port. Baud rate is irrelevant for CDC ACM; DTR must be asserted or the firmware stays silent.
/// </summary>
public sealed class SerialPortTransport : ISerialTransport
{
    private readonly SerialPort _port;

    private SerialPortTransport(SerialPort port) => _port = port;

    /// <summary>
    /// Opens the port: DTR on, 200 ms for the firmware to notice it, stale input discarded.
    /// </summary>
    public static SerialPortTransport Open(string portName)
    {
        var port = new SerialPort(portName, 115200) { ReadTimeout = 200, WriteTimeout = 2000, DtrEnable = true };
        port.Open();
        Thread.Sleep(200);
        port.DiscardInBuffer();
        return new SerialPortTransport(port);
    }

    /// <inheritdoc />
    public int Read(byte[] buffer, int offset, int count)
    {
        try
        {
            return _port.Read(buffer, offset, count);
        }
        catch (TimeoutException)
        {
            return 0;
        }
    }

    /// <inheritdoc />
    public void Write(ReadOnlySpan<byte> data) => _port.Write(data.ToArray(), 0, data.Length);

    /// <inheritdoc />
    public void Close()
    {
        try
        {
            _port.Close();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // the device may already be gone; closing is best effort
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Close();
        _port.Dispose();
    }
}

/// <summary>
/// Opener for real serial ports.
/// </summary>
public sealed class SerialPortOpener : ISerialOpener
{
    /// <inheritdoc />
    public ISerialTransport Open(string port) => SerialPortTransport.Open(port);
}
