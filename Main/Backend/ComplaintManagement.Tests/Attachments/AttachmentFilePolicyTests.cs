using ComplaintManagement.Application.Common;
using Xunit;

namespace ComplaintManagement.Tests.Attachments;

public sealed class AttachmentFilePolicyTests
{
    [Theory]
    [InlineData("evidence.pdf", "application/pdf")]
    [InlineData("photo.PNG", "image/png")]
    [InlineData("scan.jpeg", "image/jpeg")]
    [InlineData("notes.txt", "text/plain; charset=utf-8")]
    public void Supported_Extensions_Map_To_Server_Determined_Content_Types(string name, string expected)
    {
        Assert.True(AttachmentFilePolicy.TryGetContentType(name, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("script.html")]
    [InlineData("archive.zip")]
    [InlineData("image.svg")]
    [InlineData("document.docx")]
    public void Unsupported_Extensions_Are_Rejected(string name)
    {
        Assert.Throws<AttachmentValidationException>(() => AttachmentFilePolicy.SanitizeFileName(name));
    }

    [Fact]
    public void File_Name_Path_Components_Are_Removed()
    {
        Assert.Equal("evidence.pdf", AttachmentFilePolicy.SanitizeFileName("../../private/evidence.pdf"));
        Assert.Equal("evidence.pdf", AttachmentFilePolicy.SanitizeFileName("..\\private\\evidence.pdf"));
    }

    [Fact]
    public void File_Signature_Must_Match_The_Extension()
    {
        Assert.True(AttachmentFilePolicy.HasValidSignature("report.pdf", "%PDF-1.7"u8));
        Assert.False(AttachmentFilePolicy.HasValidSignature("report.pdf", "not a PDF"u8));
        Assert.True(AttachmentFilePolicy.HasValidSignature("image.png", new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
        Assert.False(AttachmentFilePolicy.HasValidSignature("image.png", "%PDF-1.7"u8));
    }
}
