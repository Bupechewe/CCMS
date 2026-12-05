using ComplaintManagement.Application.Common;
using SkiaSharp;

namespace ComplaintManagement.Infrastructure.Attachments;

/// <summary>
/// Removes hidden metadata (location, camera, owner, thumbnails, text chunks) from uploaded photos by
/// decoding the picture and writing a fresh file from its pixels only. The picture is turned upright
/// first, so a photo that relied on an orientation tag still looks right with the tag gone.
/// </summary>
public static class ImageMetadataRemover
{
    // Guards against a small file that expands to a huge picture in memory.
    public const long MaximumPixels = 40_000_000;
    public const int JpegQuality = 92;

    /// <summary>
    /// True when the file carries hidden data that <see cref="Clean"/> would remove: EXIF/XMP/comment
    /// segments in a JPEG, or text, EXIF and time chunks in a PNG. Files that are malformed or already
    /// clean return false, so a photo is never re-encoded (and degraded) a second time.
    /// </summary>
    public static bool HasPrivateMetadata(byte[] source, SKEncodedImageFormat format) =>
        format == SKEncodedImageFormat.Jpeg ? JpegHasPrivateSegments(source)
        : format == SKEncodedImageFormat.Png && PngHasPrivateChunks(source);

    private static bool JpegHasPrivateSegments(byte[] data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return false;
        var position = 2;
        while (position + 3 < data.Length)
        {
            if (data[position] != 0xFF) return false;
            var marker = data[position + 1];
            if (marker == 0xFF) { position++; continue; }
            if (marker == 0xD9 || marker == 0xDA) return false; // end of image / start of pixel data
            if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7) { position += 2; continue; }
            var length = (data[position + 2] << 8) | data[position + 3];
            if (length < 2 || position + 2 + length > data.Length) return false;
            // Allowed: JFIF (E0), ICC colour profile / multi-picture (E2), Adobe colour flag (EE).
            if (marker is 0xE1 or (>= 0xE3 and <= 0xED) or 0xEF or 0xFE) return true;
            position += 2 + length;
        }
        return false;
    }

    private static bool PngHasPrivateChunks(byte[] data)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (data.Length < 8 || !data.AsSpan(0, 8).SequenceEqual(signature)) return false;
        var position = 8;
        while (position + 12 <= data.Length)
        {
            var length = (long)((data[position] << 24) | (data[position + 1] << 16) | (data[position + 2] << 8) | data[position + 3]);
            if (length < 0 || position + 12 + length > data.Length) return false;
            var type = System.Text.Encoding.ASCII.GetString(data, position + 4, 4);
            if (type is "tEXt" or "zTXt" or "iTXt" or "eXIf" or "tIME") return true;
            if (type == "IEND") return false;
            position += (int)(12 + length);
        }
        return false;
    }

    public static byte[] Clean(byte[] source, SKEncodedImageFormat expectedFormat)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data)
            ?? throw new AttachmentValidationException("The image could not be read.");
        if (codec.EncodedFormat != expectedFormat)
            throw new AttachmentValidationException("The file content does not match its extension.");

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaximumPixels)
            throw new AttachmentValidationException("The image dimensions are too large.");

        using var decoded = SKBitmap.Decode(codec)
            ?? throw new AttachmentValidationException("The image could not be read.");
        using var upright = Orient(decoded, codec.EncodedOrigin);
        var bitmap = upright ?? decoded;

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = expectedFormat == SKEncodedImageFormat.Jpeg
            ? image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality)
            : image.Encode(SKEncodedImageFormat.Png, 100);
        if (encoded is null)
            throw new AttachmentValidationException("The image could not be processed.");
        return encoded.ToArray();
    }

    // Returns null when no change is needed; otherwise a new bitmap the caller disposes.
    private static SKBitmap? Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return null;

        float w = source.Width, h = source.Height;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity
        };

        var target = new SKBitmap(new SKImageInfo(
            swap ? source.Height : source.Width,
            swap ? source.Width : source.Height,
            source.ColorType, source.AlphaType, source.ColorSpace));
        using var canvas = new SKCanvas(target);
        canvas.SetMatrix(matrix);
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), paint: null);
        return target;
    }
}
