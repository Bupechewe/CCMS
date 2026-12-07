using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Email;
using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Controllers;

// Helpers shared by controllers.
internal static class ControllerHelpers
{
    internal static string GenerateComplaintReference() =>
        "CMP-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    internal static bool AllowsSubmission(Organization organization, string mode) => mode switch
    {
        "registered" => organization.AllowRegisteredSubmissions,
        "guest" => organization.AllowGuestSubmissions,
        "anonymous" => organization.AllowAnonymousSubmissions,
        _ => false
    };

    internal static async Task SendVerificationEmailAsync(
        User user, UserManager<User> userManager, IEmailService emailService, EmailOptions emailOptions, CancellationToken ct,
        string? continueTo = null, string? invitationToken = null)
    {
        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var baseUrl = emailOptions.VerificationBaseUrl.TrimEnd('/');
        var verificationUrl = QueryHelpers.AddQueryString($"{baseUrl}/verify-email", new Dictionary<string, string?>
        {
            ["userId"] = user.Id.ToString(),
            ["token"] = encodedToken
        });

        // The continuation is a same-origin application path. Invitation credentials travel in the fragment.
        if (invitationToken is not null)
            verificationUrl += "#invitation=" + Uri.EscapeDataString(invitationToken);
        else if (continueTo == "/organizations/new" ||
            (continueTo is not null && System.Text.RegularExpressions.Regex.IsMatch(continueTo,
                @"^/public/organizations/[a-z0-9]+(?:-[a-z0-9]+)*$")))
            verificationUrl = QueryHelpers.AddQueryString(verificationUrl, "continue", continueTo);

        var safeName = HtmlEncoder.Default.Encode(user.FullName);
        var safeUrl = HtmlEncoder.Default.Encode(verificationUrl);
        await emailService.SendEmailAsync(user.Email!, "Verify your Complaint Management System account",
            $"<p>Hello {safeName},</p><p>Confirm your email address to activate your account.</p>" +
            $"<p><a href=\"{safeUrl}\">Verify email address</a></p>" +
            "<p>This link expires in 24 hours. If you did not create this account, you can ignore this message.</p>", ct);
    }

    // No verification link here: the earlier account may have been created by someone else.
    internal static async Task SendExistingAccountNoticeAsync(
        string recipient, IEmailService emailService, EmailOptions emailOptions, CancellationToken ct)
    {
        var safeUrl = HtmlEncoder.Default.Encode($"{emailOptions.VerificationBaseUrl.TrimEnd('/')}/login");
        await emailService.SendEmailAsync(recipient, "Your Complaint Management System account",
            "<p>Someone tried to register with this email address, which already has an account. Nothing was changed.</p>" +
            $"<p>If this was you, <a href=\"{safeUrl}\">go to the sign-in page</a>. " +
            "You can request a new verification email or reset your password there.</p>" +
            "<p>If this was not you, you can ignore this message.</p>", ct);
    }

    internal static bool TryGetUserId(ClaimsPrincipal principal, out int userId) =>
        int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out userId);

    internal static Dictionary<string, string[]> Validate<T>(T request) where T : class
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);
        return results
            .SelectMany(r => r.MemberNames.DefaultIfEmpty(string.Empty).Select(member =>
                (member, message: r.ErrorMessage ?? "Invalid value.")))
            .GroupBy(x => x.member)
            .ToDictionary(g => g.Key, g => g.Select(x => x.message).ToArray());
    }
}
