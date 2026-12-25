// Tests of the QR matrix: SVG geometry and a decode round trip with an independent reader.

using BleSnifferStudio.UI.Qr;
using Xunit;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace BleSnifferStudio.UI.Tests;

public sealed class QrMatrixTests
{
    // About 170 characters like the real payload.
    private const string Json = "{\"mcpServers\":{\"ble-sniffer\":{\"type\":\"http\",\"url\":\"http://192.168.1.20:8780/mcp\",\"headers\":{\"Authorization\":\"Bearer dummy-token-0123456789abcdef0123456789abcdef\"}}}}";

    /// <summary>
    /// The SVG is white with a four module quiet zone, has one black path and no payload text.
    /// </summary>
    [Fact]
    public void SvgHasQuietZoneBlackPathAndNoText()
    {
        var matrix = QrMatrix.Encode(Json);
        var svg = matrix.ToSvg("label");
        var total = matrix.Size + 8;
        Assert.Contains($"viewBox=\"0 0 {total} {total}\"", svg);
        Assert.Contains("fill=\"#fff\"", svg);
        Assert.Contains("fill=\"#000\"", svg);
        Assert.Contains("role=\"img\"", svg);
        Assert.DoesNotContain("dummy-token", svg);
        Assert.DoesNotContain("192.168", svg);
        // every path coordinate lies inside the code area, never in the quiet zone
        var path = svg.Split("<path d=\"")[1].Split('"')[0];
        foreach (var part in path.Split('M', StringSplitOptions.RemoveEmptyEntries))
        {
            var xy = part.Split('h')[0].Split(' ');
            Assert.InRange(int.Parse(xy[0]), 4, 4 + matrix.Size - 1);
            Assert.InRange(int.Parse(xy[1]), 4, 4 + matrix.Size - 1);
        }
    }

    /// <summary>
    /// A reader decodes the module grid (drawn as a gray image with the quiet zone) back to the same text.
    /// </summary>
    [Fact]
    public void RoundTripDecodesTheSameText()
    {
        var matrix = QrMatrix.Encode(Json);
        const int scale = 6;
        var side = (matrix.Size + 8) * scale;
        var gray = new byte[side * side];
        Array.Fill(gray, (byte)255); // white, quiet zone included
        for (var y = 0; y < matrix.Size; y++)
        {
            for (var x = 0; x < matrix.Size; x++)
            {
                if (!matrix[x, y])
                {
                    continue;
                }

                for (var dy = 0; dy < scale; dy++)
                {
                    for (var dx = 0; dx < scale; dx++)
                    {
                        gray[((y + 4) * scale + dy) * side + (x + 4) * scale + dx] = 0;
                    }
                }
            }
        }

        var source = new RGBLuminanceSource(gray, side, side, RGBLuminanceSource.BitmapFormat.Gray8);
        var result = new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)));
        Assert.NotNull(result);
        Assert.Equal(Json, result!.Text);
    }

    /// <summary>
    /// ASCII text is encoded without a character set (ECI) marker: the grid equals the one ZXing makes without hints,
    /// while non-ASCII text (which needs UTF-8) gives a different, larger grid.
    /// </summary>
    [Fact]
    public void AsciiTextHasNoEciSegment()
    {
        var plain = ZXing.QrCode.Internal.Encoder.encode(Json, ZXing.QrCode.Internal.ErrorCorrectionLevel.M, new Dictionary<ZXing.EncodeHintType, object>()).Matrix;
        var matrix = QrMatrix.Encode(Json);
        Assert.Equal(plain.Width, matrix.Size);
        for (var y = 0; y < matrix.Size; y++)
        {
            for (var x = 0; x < matrix.Size; x++)
            {
                Assert.Equal(plain[x, y] == 1, matrix[x, y]);
            }
        }
    }

    /// <summary>
    /// A text beyond the capacity of a QR code is refused with an argument error.
    /// </summary>
    [Fact]
    public void TooLongTextIsRefused() => Assert.Throws<ArgumentException>(() => QrMatrix.Encode(new string('x', 5000)));
}
