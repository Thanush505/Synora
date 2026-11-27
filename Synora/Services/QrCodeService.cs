using QRCoder;

namespace Synora.Services;

/// <summary>
/// Isolated QR code PNG generator for Synora pairing URIs.
/// Never logs or persists QR payload contents.
/// </summary>
public static class QrCodeService
{
    public static byte[] GeneratePngBytes(string payloadText, int pixelsPerModule = 10)
    {
        if (string.IsNullOrWhiteSpace(payloadText))
        {
            throw new ArgumentException("QR payload text cannot be empty.", nameof(payloadText));
        }

        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(payloadText, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data);
        return png.GetGraphic(Math.Clamp(pixelsPerModule, 4, 20));
    }
}
