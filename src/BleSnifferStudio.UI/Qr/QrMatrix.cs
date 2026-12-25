// QR code matrix and its SVG drawing. Encoding is done by ZXing.Net (pure managed, no System.Drawing).

using System.Globalization;
using System.Text;

namespace BleSnifferStudio.UI.Qr;

/// <summary>
/// A QR code as a square grid of dark and light modules. Drawing it as SVG gives the same picture in the browser and in
/// every window shell: black modules on a white background with a quiet zone, independent of the colour theme.
/// </summary>
public sealed class QrMatrix
{
    /// <summary>
    /// Width of the empty border around the code in modules (the QR standard asks for four).
    /// </summary>
    public const int QuietZone = 4;

    private readonly bool[,] _dark;

    private QrMatrix(bool[,] dark) => _dark = dark;

    /// <summary>
    /// Number of modules per side (without the quiet zone).
    /// </summary>
    public int Size => _dark.GetLength(0);

    /// <summary>
    /// True when the module at column <paramref name="x"/>, row <paramref name="y"/> is dark.
    /// </summary>
    public bool this[int x, int y] => _dark[x, y];

    /// <summary>
    /// Encodes <paramref name="text"/> (ASCII, else UTF-8) with error correction level M.
    /// </summary>
    /// <exception cref="ArgumentException">The text does not fit into the largest QR code.</exception>
    public static QrMatrix Encode(string text)
    {
        // Plain ASCII is encoded without an ECI segment (every scanner reads it); only other text asks for UTF-8.
        var hints = new Dictionary<ZXing.EncodeHintType, object>();
        if (text.Any(ch => ch > 127))
        {
            hints[ZXing.EncodeHintType.CHARACTER_SET] = "UTF-8";
        }

        ZXing.QrCode.Internal.ByteMatrix matrix;
        try
        {
            matrix = ZXing.QrCode.Internal.Encoder.encode(text, ZXing.QrCode.Internal.ErrorCorrectionLevel.M, hints).Matrix;
        }
        catch (ZXing.WriterException ex)
        {
            throw new ArgumentException("the text is too long for a QR code", nameof(text), ex);
        }

        var dark = new bool[matrix.Width, matrix.Height];
        for (var x = 0; x < matrix.Width; x++)
        {
            for (var y = 0; y < matrix.Height; y++)
            {
                dark[x, y] = matrix[x, y] == 1; // ZXing: 1 = dark, 0 = light
            }
        }

        return new QrMatrix(dark);
    }

    /// <summary>
    /// The code as an inline SVG: white square, quiet zone, one black path (a run of dark modules per row). The markup
    /// holds no text of the payload.
    /// </summary>
    /// <param name="label">Accessible name of the picture (generic, never the payload).</param>
    public string ToSvg(string label)
    {
        var total = Size + 2 * QuietZone;
        var path = new StringBuilder();
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                if (!_dark[x, y])
                {
                    continue;
                }

                var start = x;
                while (x + 1 < Size && _dark[x + 1, y])
                {
                    x++; // extend the run to the right
                }

                var length = x - start + 1;
                path.Append(CultureInfo.InvariantCulture, $"M{start + QuietZone} {y + QuietZone}h{length}v1h-{length}z");
            }
        }

        var inv = CultureInfo.InvariantCulture;
        return string.Create(inv, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {total}\" role=\"img\" aria-label=\"{System.Net.WebUtility.HtmlEncode(label)}\" " +
            $"shape-rendering=\"crispEdges\" class=\"qr-svg\"><rect width=\"{total}\" height=\"{total}\" fill=\"#fff\"/><path d=\"{path}\" fill=\"#000\"/></svg>");
    }
}
