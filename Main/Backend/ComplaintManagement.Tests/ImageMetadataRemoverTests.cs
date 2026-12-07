using ComplaintManagement.Application.Common;
using ComplaintManagement.Infrastructure.Attachments;
using ComplaintManagement.Infrastructure.Jobs;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using SkiaSharp;
using Xunit;

namespace ComplaintManagement.Tests;

// Real image bytes for tests: a white picture with a red block in the top-left corner.
internal static class TestImages
{
    public const string Secret = "SECRET-GPS-OWNER-MARKER";

    public static byte[] Picture(SKEncodedImageFormat format, int width = 64, int height = 32)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using (var canvas = new SKCanvas(bitmap))
        using (var red = new SKPaint { Color = SKColors.Red })
            canvas.DrawRect(0, 0, 16, 16, red);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(format, 100).ToArray();
    }

    public static byte[] PngWithTextChunk(byte[] png)
    {
        var chunk = Chunk("tEXt", Encoding.Latin1.GetBytes("Author\0" + Secret));
        const int afterSignatureAndHeader = 8 + 25; // signature + IHDR chunk
        return [.. png[..afterSignatureAndHeader], .. chunk, .. png[afterSignatureAndHeader..]];
    }

    public static byte[] PngWithSize(byte[] png, int width, int height)
    {
        var copy = (byte[])png.Clone();
        WriteInt(copy, 16, width);
        WriteInt(copy, 20, height);
        WriteInt(copy, 29, (int)Crc(copy.AsSpan(12, 17)));
        return copy;
    }

    // JPEG with an EXIF orientation tag and a comment, the kind of extras a phone adds.
    public static byte[] JpegWithMetadata(byte[] jpeg, int orientation)
    {
        byte[] tiff =
        [
            0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00
        ];
        byte[] exif = [.. "Exif\0\0"u8.ToArray(), .. tiff];
        var comment = Encoding.ASCII.GetBytes(Secret);
        byte[] segments =
        [
            0xFF, 0xE1, (byte)((exif.Length + 2) >> 8), (byte)((exif.Length + 2) & 0xFF), .. exif,
            0xFF, 0xFE, (byte)((comment.Length + 2) >> 8), (byte)((comment.Length + 2) & 0xFF), .. comment
        ];
        return [.. jpeg[..2], .. segments, .. jpeg[2..]];
    }

    public static bool Contains(byte[] data, string text) =>
        data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    private static byte[] Chunk(string type, byte[] body)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        var crc = Crc([.. typeBytes, .. body]);
        var result = new byte[12 + body.Length];
        WriteInt(result, 0, body.Length);
        typeBytes.CopyTo(result, 4);
        body.CopyTo(result, 8);
        WriteInt(result, 8 + body.Length, (int)crc);
        return result;
    }

    private static void WriteInt(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}

public sealed class ImageMetadataRemoverTests
{
    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    public void Test_Images_Are_Real_Images(SKEncodedImageFormat format)
    {
        using var codec = SKCodec.Create(SKData.CreateCopy(TestImages.Picture(format)));
        Assert.NotNull(codec);
        Assert.Equal(format, codec!.EncodedFormat);
    }

    [Fact]
    public void Png_Text_Metadata_Is_Removed_And_Pixels_Are_Kept()
    {
        var withMetadata = TestImages.PngWithTextChunk(TestImages.Picture(SKEncodedImageFormat.Png));
        Assert.True(TestImages.Contains(withMetadata, TestImages.Secret));

        var cleaned = ImageMetadataRemover.Clean(withMetadata, SKEncodedImageFormat.Png);

        Assert.False(TestImages.Contains(cleaned, TestImages.Secret));
        using var bitmap = SKBitmap.Decode(cleaned);
        Assert.Equal((64, 32), (bitmap.Width, bitmap.Height));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(8, 8));
        Assert.Equal(SKColors.White, bitmap.GetPixel(40, 8));
    }

    [Fact]
    public void Jpeg_Metadata_Is_Removed_And_Upright_Photo_Is_Unchanged()
    {
        var withMetadata = TestImages.JpegWithMetadata(TestImages.Picture(SKEncodedImageFormat.Jpeg), orientation: 1);
        Assert.True(TestImages.Contains(withMetadata, TestImages.Secret));

        var cleaned = ImageMetadataRemover.Clean(withMetadata, SKEncodedImageFormat.Jpeg);

        Assert.False(TestImages.Contains(cleaned, TestImages.Secret));
        Assert.False(TestImages.Contains(cleaned, "Exif"));
        using var bitmap = SKBitmap.Decode(cleaned);
        Assert.Equal((64, 32), (bitmap.Width, bitmap.Height));
        AssertRed(bitmap.GetPixel(8, 8));
        AssertWhite(bitmap.GetPixel(40, 8));
    }

    [Fact]
    public void Jpeg_Orientation_Is_Applied_So_The_Photo_Stays_Upright_Without_The_Tag()
    {
        // Orientation 6 means "rotate 90 degrees clockwise to display": the red top-left block belongs top-right.
        var withMetadata = TestImages.JpegWithMetadata(TestImages.Picture(SKEncodedImageFormat.Jpeg), orientation: 6);
        using (var codec = SKCodec.Create(SKData.CreateCopy(withMetadata)))
            Assert.Equal(SKEncodedOrigin.RightTop, codec!.EncodedOrigin);

        var cleaned = ImageMetadataRemover.Clean(withMetadata, SKEncodedImageFormat.Jpeg);

        using var cleanedCodec = SKCodec.Create(SKData.CreateCopy(cleaned));
        Assert.Equal(SKEncodedOrigin.TopLeft, cleanedCodec!.EncodedOrigin);
        using var bitmap = SKBitmap.Decode(cleaned);
        Assert.Equal((32, 64), (bitmap.Width, bitmap.Height));
        AssertRed(bitmap.GetPixel(24, 8));
        AssertWhite(bitmap.GetPixel(8, 8));
        AssertWhite(bitmap.GetPixel(24, 40));
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public void Every_Orientation_Puts_The_Marker_Where_A_Viewer_Would_Show_It(int orientation)
    {
        var source = TestImages.JpegWithMetadata(TestImages.Picture(SKEncodedImageFormat.Jpeg), orientation);
        var cleaned = ImageMetadataRemover.Clean(source, SKEncodedImageFormat.Jpeg);
        using var bitmap = SKBitmap.Decode(cleaned);

        // Expected corner of the 16x16 marker after display, from the EXIF orientation definition.
        var swapped = orientation >= 5;
        Assert.Equal(swapped ? (32, 64) : (64, 32), (bitmap.Width, bitmap.Height));
        var (x, y) = orientation switch
        {
            1 => (8, 8),
            2 => (bitmap.Width - 9, 8),
            3 => (bitmap.Width - 9, bitmap.Height - 9),
            4 => (8, bitmap.Height - 9),
            5 => (8, 8),
            6 => (bitmap.Width - 9, 8),
            7 => (bitmap.Width - 9, bitmap.Height - 9),
            _ => (8, bitmap.Height - 9)
        };
        AssertRed(bitmap.GetPixel(x, y));
        // The opposite corner of the picture is white.
        AssertWhite(bitmap.GetPixel(bitmap.Width - 1 - x, bitmap.Height - 1 - y));
    }

    [Fact]
    public void Files_That_Only_Look_Like_Images_Are_Rejected()
    {
        var fake = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 1, 2 };
        Assert.Throws<AttachmentValidationException>(() => ImageMetadataRemover.Clean(fake, SKEncodedImageFormat.Png));
        Assert.Throws<AttachmentValidationException>(() =>
            ImageMetadataRemover.Clean([0xFF, 0xD8, 0xFF, 0x00, 0x01], SKEncodedImageFormat.Jpeg));
    }

    [Fact]
    public void An_Image_Whose_Real_Format_Differs_From_Its_Extension_Is_Rejected()
    {
        var png = TestImages.Picture(SKEncodedImageFormat.Png);
        Assert.Throws<AttachmentValidationException>(() => ImageMetadataRemover.Clean(png, SKEncodedImageFormat.Jpeg));
    }

    [Fact]
    public void Images_With_Absurd_Dimensions_Are_Rejected_Before_Decoding()
    {
        var huge = TestImages.PngWithSize(TestImages.Picture(SKEncodedImageFormat.Png), 30_000, 30_000);
        var error = Assert.Throws<AttachmentValidationException>(() => ImageMetadataRemover.Clean(huge, SKEncodedImageFormat.Png));
        Assert.Contains("too large", error.Message);
    }

    [Fact]
    public async Task Stored_Photo_Has_No_Metadata_And_Its_Size_And_Hash_Describe_The_Stored_File()
    {
        using var root = new TemporaryDirectory();
        var storage = new LocalAttachmentStorage(
            Options.Create(new AttachmentStorageOptions { RootPath = Path.Combine(root.Path, "files") }),
            new TestEnvironment(root.Path));
        var upload = TestImages.JpegWithMetadata(TestImages.Picture(SKEncodedImageFormat.Jpeg), orientation: 6);

        var stored = await storage.SaveAsync(new MemoryStream(upload), "Holiday Photo.JPG", CancellationToken.None);

        await using var read = await storage.OpenReadAsync(stored.StorageKey, CancellationToken.None);
        using var copy = new MemoryStream();
        await read!.CopyToAsync(copy);
        var bytes = copy.ToArray();
        Assert.False(TestImages.Contains(bytes, TestImages.Secret));
        Assert.NotEqual(upload.Length, bytes.Length);
        Assert.Equal(bytes.LongLength, stored.SizeBytes);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), stored.Sha256Hash);
        Assert.Equal("image/jpeg", stored.ContentType);
    }

    [Fact]
    public async Task Stored_Text_And_Fake_Images_Behave_As_Before()
    {
        using var root = new TemporaryDirectory();
        var storage = new LocalAttachmentStorage(
            Options.Create(new AttachmentStorageOptions { RootPath = Path.Combine(root.Path, "files") }),
            new TestEnvironment(root.Path));

        var text = Encoding.UTF8.GetBytes("plain evidence");
        var stored = await storage.SaveAsync(new MemoryStream(text), "note.txt", CancellationToken.None);
        Assert.Equal(text.LongLength, stored.SizeBytes);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(text)), stored.Sha256Hash);

        await Assert.ThrowsAsync<AttachmentValidationException>(() => storage.SaveAsync(
            new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10, 0, 1, 2]), "fake.png", CancellationToken.None));
        Assert.Empty(Directory.GetFiles(Path.Combine(root.Path, "files"), ".*.tmp"));
    }

    [Theory]
    [InlineData(1, "John Banda passport.PNG", "attachment-1.png")]
    [InlineData(12, "Holiday.jpeg", "attachment-12.jpeg")]
    [InlineData(3, "scan.PDF", "attachment-3.pdf")]
    [InlineData(4, "no extension.txt", "attachment-4.txt")]
    public void Anonymous_File_Names_Keep_Only_A_Sequence_And_The_Type(int sequence, string original, string expected) =>
        Assert.Equal(expected, AttachmentFilePolicy.AnonymousFileName(sequence, original));

    [Fact]
    public void Detector_Finds_Hidden_Data_And_Ignores_Clean_And_Broken_Files()
    {
        var png = TestImages.Picture(SKEncodedImageFormat.Png);
        var jpeg = TestImages.Picture(SKEncodedImageFormat.Jpeg);

        Assert.True(ImageMetadataRemover.HasPrivateMetadata(TestImages.PngWithTextChunk(png), SKEncodedImageFormat.Png));
        Assert.True(ImageMetadataRemover.HasPrivateMetadata(TestImages.JpegWithMetadata(jpeg, 6), SKEncodedImageFormat.Jpeg));
        Assert.False(ImageMetadataRemover.HasPrivateMetadata(png, SKEncodedImageFormat.Png));
        Assert.False(ImageMetadataRemover.HasPrivateMetadata(jpeg, SKEncodedImageFormat.Jpeg));
        Assert.False(ImageMetadataRemover.HasPrivateMetadata(Encoding.ASCII.GetBytes("not an image at all"), SKEncodedImageFormat.Png));
        Assert.False(ImageMetadataRemover.HasPrivateMetadata(jpeg.AsSpan(0, 30).ToArray(), SKEncodedImageFormat.Jpeg));
        Assert.False(ImageMetadataRemover.HasPrivateMetadata(png, SKEncodedImageFormat.Jpeg));
    }

    [Fact]
    public void Cleaned_Files_Are_Detected_As_Clean_So_They_Are_Never_Re_Encoded()
    {
        var png = ImageMetadataRemover.Clean(
            TestImages.PngWithTextChunk(TestImages.Picture(SKEncodedImageFormat.Png)), SKEncodedImageFormat.Png);
        var jpeg = ImageMetadataRemover.Clean(
            TestImages.JpegWithMetadata(TestImages.Picture(SKEncodedImageFormat.Jpeg), 6), SKEncodedImageFormat.Jpeg);

        Assert.False(ImageMetadataRemover.HasPrivateMetadata(png, SKEncodedImageFormat.Png));
        Assert.False(ImageMetadataRemover.HasPrivateMetadata(jpeg, SKEncodedImageFormat.Jpeg));
    }

    [Fact]
    public async Task Cleanup_Command_Does_Nothing_Unless_Its_Switch_Is_Given()
    {
        using var output = new StringWriter();
        Assert.False(await StoredPhotoCleanupCommand.RunIfRequestedAsync(null!, ["--urls", "http://localhost"], output));
        Assert.Equal(string.Empty, output.ToString());
    }

    private static void AssertRed(SKColor c) => Assert.True(c.Red > 200 && c.Green < 80 && c.Blue < 80, c.ToString());
    private static void AssertWhite(SKColor c) => Assert.True(c.Red > 200 && c.Green > 200 && c.Blue > 200, c.ToString());

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ccms-image-tests", Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
    }

    private sealed class TestEnvironment(string contentRoot) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = System.IO.Path.Combine(contentRoot, "wwwroot");
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
