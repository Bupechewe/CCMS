using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Attachments;
using ComplaintManagement.Api.Endpoints;
using ComplaintManagement.Api.DTOs;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Api.Services;
using ComplaintManagement.Api.Services.Email;
using ComplaintManagement.Api.Services.Notifications;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ComplaintDatabase")
    ?? throw new InvalidOperationException("Database connection string is missing.");
builder.Services.AddDbContext<ComplaintDbContext>(options => options.UseSqlServer(connectionString));

builder.Services
    .AddIdentityCore<User>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.AllowedForNewUsers = true;
        options.SignIn.RequireConfirmedEmail = true;
    })
    .AddRoles<IdentityRole<int>>()
    .AddEntityFrameworkStores<ComplaintDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(24));

var jwtSigningKey = builder.Configuration["Jwt:SigningKey"]
    ?? throw new InvalidOperationException("JWT signing key is missing.");
var jwtIssuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException("JWT issuer is missing.");
var jwtAudience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException("JWT audience is missing.");

byte[] signingKeyBytes;
try
{
    signingKeyBytes = Convert.FromBase64String(jwtSigningKey);
}
catch (FormatException)
{
    throw new InvalidOperationException("JWT signing key must be valid Base64.");
}
if (signingKeyBytes.Length < 32)
    throw new InvalidOperationException("JWT signing key must contain at least 32 bytes.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.Events = new JwtBearerEvents { OnTokenValidated = AccountSession.ValidateAsync };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

// Resolve frontend origins through DI when CORS options are configured.
// This includes configuration overrides supplied by integration-test hosts.
builder.Services.AddCors();

builder.Services
    .AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
    .Configure<IConfiguration, IHostEnvironment>(
        (options, configuration, environment) =>
        {
            var allowedOrigins = configuration
                .GetSection("Cors:AllowedOrigins")
                .Get<string[]>() ?? [];

            foreach (var origin in allowedOrigins)
            {
                if (!Uri.TryCreate(
                        origin,
                        UriKind.Absolute,
                        out var parsed) ||
                    (parsed.Scheme != Uri.UriSchemeHttps &&
                     parsed.Scheme != Uri.UriSchemeHttp) ||
                    !string.Equals(
                        origin,
                        parsed.GetLeftPart(UriPartial.Authority),
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "CORS origins must be valid HTTP(S) origins without paths.");
                }

                if (!environment.IsDevelopment() &&
                    parsed.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidOperationException(
                        "Production CORS origins must use HTTPS.");
                }
            }

            options.AddPolicy("ConfiguredFrontend", policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod();
            });
        });

builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("public-intake", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("attachments", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
});
// Standardize unexpected API errors without exposing internals.
builder.Services.AddProblemDetails();

builder.Services.AddOpenApi();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddOptions<EmailOptions>()
    .Bind(builder.Configuration.GetSection("Email"))
    .Validate(o => !string.IsNullOrWhiteSpace(o.SmtpHost), "Email SMTP host is required.")
    .Validate(o => o.SmtpPort is > 0 and <= 65535, "Email SMTP port is invalid.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.SmtpUsername), "Email SMTP username is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.SmtpPassword), "Email SMTP password is required.")
    .Validate(o => MailAddress.TryCreate(o.SenderEmail, out var sender) && sender.Address == o.SenderEmail,
        "Email sender must be a valid email address.")
    .Validate(o => !builder.Environment.IsProduction() || !o.UsesSandboxSmtp,
        "Production email requires an SMTP relay that delivers to real inboxes.")
    .Validate(o => o.HasValidLinkBase(builder.Environment.IsProduction()),
        "Email:VerificationBaseUrl must be the frontend HTTP(S) base URL without a query or fragment. Production requires a public HTTPS URL.")
    .ValidateOnStart();
builder.Services.AddTransient<IEmailService, MailKitEmailService>();
builder.Services.Configure<AttachmentStorageOptions>(builder.Configuration.GetSection("AttachmentStorage"));
builder.Services.Configure<AnonymousRetentionOptions>(builder.Configuration.GetSection("AnonymousRetention"));
builder.Services.AddSingleton<IAttachmentStorage, LocalAttachmentStorage>();
builder.Services.AddHostedService<AttachmentRetentionWorker>();
builder.Services.AddHostedService<AnonymousComplaintRetentionWorker>();
builder.Services.AddHostedService<ComplaintManagement.Api.Services.Notifications.NotificationDeliveryWorker>();
builder.Services.AddHostedService<ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>();

var app = builder.Build();
_ = app.Services.GetRequiredService<IAttachmentStorage>(); // Fail fast if private storage is misconfigured.

// One-off maintenance: `-- --clean-stored-photos [--apply]` cleans old photos and exits without serving requests.
if (await ComplaintManagement.Api.Attachments.StoredPhotoCleanupCommand.RunIfRequestedAsync(app.Services, args, Console.Out))
    return;

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Catch unhandled request exceptions before routing to endpoints.
app.UseExceptionHandler();

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors("ConfiguredFrontend");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.Use(OrganizationComplaintBoundary.InvokeAsync);
app.MapAccountEndpoints();
app.MapComplaintAttachmentEndpoints();
app.MapComplaintWorkspaceEndpoints();
app.MapWorkflowPublicationEndpoints();
app.MapOrganizationAuditEndpoints();
app.MapComplaintActivityEndpoints();
app.MapPublicComplaintTimelineEndpoints();
app.MapComplaintCategoryEndpoints();
app.MapOrganizationDepartmentEndpoints();
app.MapOrganizationProfileEndpoints();
app.MapOrganizationSetupEndpoints();
app.MapPublicComplaintConfigurationEndpoints();
app.MapComplaintClassificationEndpoints();
app.MapOrganizationReportingEndpoints();
app.MapOrganizationSlaPolicyEndpoints();
app.MapComplaintSlaEndpoints();
app.MapNotificationPreferenceEndpoints();
app.MapInAppNotificationEndpoints();

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "Healthy",
    application = "Complaint Management System",
    timestamp = DateTime.UtcNow
})).WithTags("System");

app.MapGet("/api/health/database", async (ComplaintDbContext db, CancellationToken ct) =>
{
    try
    {
        var connected = await db.Database.CanConnectAsync(ct);
        return connected
            ? Results.Ok(new { database = "Connected" })
            : Results.Problem(title: "Database unavailable", statusCode: 503);
    }
    catch
    {
        return Results.Problem(title: "Database connection failed", statusCode: 503,
            detail: "The database could not be reached. Check server logs for diagnostic details.");
    }
}).WithTags("System");

var auth = app.MapGroup("/api/auth").WithTags("Authentication").RequireRateLimiting("auth");

auth.MapPost("/register", async (
    RegisterRequest request,
    UserManager<User> userManager,
    IEmailService emailService,
    IOptions<EmailOptions> emailOptions,
    ComplaintDbContext db,
    CancellationToken ct) =>
{
    var validation = Validate(request);
    if (validation.Count > 0)
        return Results.ValidationProblem(validation);

    var email = request.Email.Trim();
    if (request.InvitationToken is not null)
    {
        var invitation = await InvitationAccess.Pending(db, request.InvitationToken, DateTime.UtcNow)
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (invitation is null || !InvitationAccess.TryGetRole(invitation.Role, out _) ||
            !string.Equals(invitation.NormalizedEmail, userManager.NormalizeEmail(email), StringComparison.Ordinal))
            return Results.BadRequest(new { message = "Use the invited email address and a current invitation." });
    }

    var user = new User
    {
        FullName = request.FullName.Trim(),
        Email = email,
        UserName = email,
        IsActive = true,
        EmailConfirmed = false
    };

    var registrationFailed = new { message = "Registration could not be completed. Check your details and try again." };
    if (!await AccountEntry.MeetsPasswordPolicyAsync(userManager, user, request.Password))
        return Results.BadRequest(registrationFailed);

    // New and already-registered addresses get the same response. Only the mailbox owner learns the difference.
    var alreadyRegistered = await userManager.FindByEmailAsync(email) is not null;
    if (alreadyRegistered)
    {
        AccountEntry.SpendPasswordHashingTime(userManager, request.Password);
    }
    else
    {
        try
        {
            var created = await userManager.CreateAsync(user, request.Password);
            if (!created.Succeeded)
            {
                // A parallel request can register the address between the lookup and the insert.
                alreadyRegistered = created.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName");
                if (!alreadyRegistered)
                    return Results.BadRequest(registrationFailed);
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            alreadyRegistered = true;
        }
    }

    try
    {
        if (alreadyRegistered)
            await SendExistingAccountNoticeAsync(email, emailService, emailOptions.Value, ct);
        else
            await SendVerificationEmailAsync(user, userManager, emailService, emailOptions.Value, ct,
                request.ContinueTo, request.InvitationToken);
    }
    catch (Exception) when (!ct.IsCancellationRequested)
    {
        return Results.Problem(title: "Account created, but verification email could not be sent.",
            detail: "Request a new verification email from the sign-in page.", statusCode: 503,
            extensions: new Dictionary<string, object?> { ["code"] = "verification_email_unavailable" });
    }

    return Results.Created("/api/auth/register", new
    {
        message = emailOptions.Value.UsesSandboxSmtp
            ? "Open the verification link in the Mailtrap Sandbox inbox before signing in."
            : "Open the verification link in your email before signing in.",
        email,
        emailConfirmed = false
    });
}).WithName("Register");

auth.MapPost("/confirm-email", async (
    ConfirmEmailRequest request,
    UserManager<User> userManager) =>
{
    var validation = Validate(request);
    if (validation.Count > 0)
        return Results.ValidationProblem(validation);

    if (!int.TryParse(request.UserId, out var userId))
        return Results.BadRequest(new { message = "Invalid verification request." });

    var user = await userManager.FindByIdAsync(userId.ToString());
    if (user is null)
        return Results.BadRequest(new { message = "Invalid or expired verification link." });

    if (user.EmailConfirmed)
        return Results.Ok(new { message = "Email address is already verified." });

    try
    {
        var decoded = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
        var result = await userManager.ConfirmEmailAsync(user, decoded);
        if (!result.Succeeded)
            return Results.BadRequest(new { message = "Invalid or expired verification link." });
    }
    catch (FormatException)
    {
        return Results.BadRequest(new { message = "Invalid or expired verification link." });
    }

    return Results.Ok(new { message = "Email address verified. You can now sign in." });
}).WithName("ConfirmEmail");

auth.MapPost("/resend-verification", async (
    ResendVerificationRequest request,
    UserManager<User> userManager,
    IEmailService emailService,
    IOptions<EmailOptions> emailOptions,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    var validation = Validate(request);
    if (validation.Count > 0)
        return Results.ValidationProblem(validation);

    var message = emailOptions.Value.UsesSandboxSmtp
        ? "If an unverified account exists for this email address, a verification link will be sent to the Mailtrap Sandbox inbox."
        : "If an unverified account exists for this email address, a verification link will be sent.";
    var user = await userManager.FindByEmailAsync(request.Email.Trim());
    if (user is { IsActive: true, EmailConfirmed: false })
    {
        try
        {
            await SendVerificationEmailAsync(user, userManager, emailService, emailOptions.Value, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("A verification email could not be resent.");
        }
    }

    return Results.Ok(new { message });
}).WithName("ResendVerification");

// Return an identical public response regardless of account existence.
auth.MapPost("/forgot-password", async (
    ForgotPasswordRequest request,
    UserManager<User> userManager,
    IEmailService emailService,
    IOptions<EmailOptions> emailOptions,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    var validation = Validate(request);
    if (validation.Count > 0)
        return Results.ValidationProblem(validation);

    const string responseMessage =
        "If an eligible account exists for this email address, a password reset link will be sent.";

    var user = await userManager.FindByEmailAsync(request.Email.Trim());

    if (user is null || !user.IsActive || !user.EmailConfirmed)
        return Results.Ok(new { message = responseMessage });

    var token = await userManager.GeneratePasswordResetTokenAsync(user);
    var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    var baseUrl = emailOptions.Value.VerificationBaseUrl.TrimEnd('/');
    var resetUrl = QueryHelpers.AddQueryString(
        $"{baseUrl}/reset-password",
        new Dictionary<string, string?>
        {
            ["userId"] = user.Id.ToString(),
            ["token"] = encodedToken
        });

    try
    {
        var safeUrl = HtmlEncoder.Default.Encode(resetUrl);

        await emailService.SendEmailAsync(
            user.Email!,
            "Reset your Complaint Management System password",
            "<p>We received a request to reset your password.</p>" +
            $"<p><a href=\"{safeUrl}\">Reset your password</a></p>" +
            "<p>This link expires in 24 hours. " +
            "If you did not request this change, ignore this email.</p>",
            ct);
    }
    catch (Exception) when (!ct.IsCancellationRequested)
    {
        // Do not expose account existence or email-delivery failures to callers.
        // Do not log the recipient, reset token, or reset URL.
        logger.LogWarning(
            "A password recovery email could not be delivered.");
    }

    return Results.Ok(new { message = responseMessage });
}).WithName("ForgotPassword");

auth.MapPost("/reset-password", async (
    ResetPasswordRequest request,
    UserManager<User> userManager) =>
{
    var validation = Validate(request);
    if (validation.Count > 0)
        return Results.ValidationProblem(validation);

    const string invalidRequestMessage =
        "The password reset request is invalid or expired.";

    if (!int.TryParse(request.UserId, out var userId))
        return Results.BadRequest(new { message = invalidRequestMessage });

    var user = await userManager.FindByIdAsync(userId.ToString());

    if (user is null || !user.IsActive || !user.EmailConfirmed)
        return Results.BadRequest(new { message = invalidRequestMessage });

    string decodedToken;

    try
    {
        decodedToken = Encoding.UTF8.GetString(
            WebEncoders.Base64UrlDecode(request.Token));
    }
    catch (FormatException)
    {
        return Results.BadRequest(new { message = invalidRequestMessage });
    }

    var result = await userManager.ResetPasswordAsync(
        user, decodedToken, request.NewPassword);

    if (!result.Succeeded)
        return Results.BadRequest(new { message = invalidRequestMessage });

    return Results.Ok(new
    {
        message = "Password reset successfully. You can now sign in."
    });
}).WithName("ResetPassword");

auth.MapPost("/login", async (
    LoginRequest request,
    UserManager<User> userManager,
    SignInManager<User> signInManager,
    IConfiguration configuration, HttpContext http, ILogger<Program> logger) =>
{
    http.Response.Headers.CacheControl = "private, no-store";
    var validation = Validate(request);
    if (validation.Count > 0)
        return Results.ValidationProblem(validation);

    var email = request.Email.Trim();
    var user = await userManager.FindByEmailAsync(email);
    if (user is null || !user.IsActive)
    {
        AccountEntry.SpendPasswordHashingTime(userManager, request.Password);
        logger.LogInformation("Account sign-in denied.");
        return Results.Unauthorized();
    }

    if (!await userManager.IsEmailConfirmedAsync(user))
    {
        var unconfirmed = await AccountEntry.CheckUnconfirmedAsync(userManager, user, request.Password);
        logger.LogInformation("Account sign-in denied.");
        return unconfirmed switch
        {
            UnconfirmedSignIn.VerificationRequired =>
                Results.Json(new { message = "Verify your email address before signing in." }, statusCode: 403),
            UnconfirmedSignIn.LockedOut =>
                Results.Problem(title: "Account temporarily locked.", statusCode: 423),
            _ => Results.Unauthorized()
        };
    }

    var signIn = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
    if (!signIn.Succeeded)
    {
        logger.LogInformation("Account sign-in denied.");
        if (signIn.IsLockedOut)
            return Results.Problem(title: "Account temporarily locked.", statusCode: 423);
        return Results.Unauthorized();
    }

    if (string.IsNullOrEmpty(user.SecurityStamp))
    {
        var initialized = await userManager.UpdateSecurityStampAsync(user);
        if (!initialized.Succeeded)
            return Results.Conflict(new { message = "Account details changed during sign-in. Try again." });
    }

    var now = DateTime.UtcNow;
    var expires = now.AddMinutes(30);
    var claims = new List<Claim>
    {
        new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
        new(JwtRegisteredClaimNames.Email, user.Email!),
        new(JwtRegisteredClaimNames.Name, user.FullName),
        new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        new(AccountSession.VersionClaim, AccountSession.GetVersion(user.SecurityStamp!))
    };
    var key = new SymmetricSecurityKey(Convert.FromBase64String(configuration["Jwt:SigningKey"]!));
    var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
    var token = new JwtSecurityToken(
        issuer: configuration["Jwt:Issuer"],
        audience: configuration["Jwt:Audience"],
        claims: claims,
        notBefore: now,
        expires: expires,
        signingCredentials: credentials);

    logger.LogInformation("Account {UserId} signed in.", user.Id);
    return Results.Ok(new
    {
        accessToken = new JwtSecurityTokenHandler().WriteToken(token),
        tokenType = "Bearer",
        expiresAt = expires,
        user = new { user.Id, user.FullName, user.Email }
    });
}).WithName("Login");

var complaints = app.MapGroup("/api").RequireAuthorization();
var publicIntake = app.MapGroup("/api/public").AllowAnonymous();

// Returns only active organizations in which the authenticated user has
// an active membership. Organization IDs supplied by clients are never
// treated as proof of membership.
complaints.MapGet("/organizations", async (
    ClaimsPrincipal principal,
    ComplaintDbContext db,
    CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId))
        return Results.Unauthorized();

    return Results.Ok(await AccountEndpoints.ReadMembershipsAsync(userId, db, ct));
}).WithTags("Organizations");

// Retrieves one organization only when the caller has an active membership.
complaints.MapGet("/organizations/{organizationId:int}", async (
    int organizationId,
    ClaimsPrincipal principal,
    ComplaintDbContext db,
    CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId))
        return Results.Unauthorized();

    var userIsActive = await db.Users.AnyAsync(u => u.Id == userId && u.IsActive, ct);
    if (!userIsActive)
        return Results.Forbid();

    var organization = await db.OrganizationMemberships
        .AsNoTracking()
        .Where(m => m.OrganizationId == organizationId &&
                    m.UserId == userId &&
                    m.IsActive &&
                    m.Organization.IsActive)
        .Select(m => new
        {
            m.Organization.Id,
            m.Organization.Name,
            m.Organization.Slug,
            m.Role,
            m.JoinedAt,
            m.Organization.SetupCompletedAt,
            m.Organization.CreatedAt
        })
        .SingleOrDefaultAsync(ct);

    return organization is null ? Results.Forbid() : Results.Ok(organization);
}).WithTags("Organizations");

complaints.MapPost("/organizations", async (
    CreateOrganizationRequest request,
    ClaimsPrincipal principal,
    ComplaintDbContext db,
    CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId))
        return Results.Unauthorized();

    var errors = Validate(request);
    if (errors.Count > 0)
        return Results.ValidationProblem(errors);

    var name = request.Name.Trim();
    var slug = request.Slug.Trim().ToLowerInvariant();

    if (name.Length is < 2 or > 200)
        return Results.BadRequest(new { message = "Organization name must contain 2–200 characters." });

    if (!System.Text.RegularExpressions.Regex.IsMatch(
        slug, @"^[a-z0-9]+(?:-[a-z0-9]+)*$"))
        return Results.BadRequest(new
        {
            message = "Slug must contain only lowercase letters, numbers and single hyphens between segments."
        });

    var userIsActive = await db.Users.AnyAsync(
        u => u.Id == userId && u.IsActive && u.EmailConfirmed, ct);

    if (!userIsActive)
        return Results.Forbid();

    var profileError = OrganizationProfileEndpoints.ValidateOptionalProfile(request);
    if (profileError is not null) return profileError;

    var now = DateTime.UtcNow;
    var organization = new Organization
    {
        Name = name,
        Slug = slug,
        Description = request.Description,
        Website = request.Website,
        PublicContactEmail = request.PublicContactEmail,
        CreatedAt = now,
        IsActive = true
    };

    var membership = new OrganizationMembership
    {
        Organization = organization,
        UserId = userId,
        Role = "Owner",
        JoinedAt = now,
        IsActive = true
    };

    db.Organizations.Add(organization);
    db.OrganizationMemberships.Add(membership);

    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    try
    {
        await db.SaveChangesAsync(ct);
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organization.Id, ActorUserId = userId, TargetUserId = userId,
            OccurredAt = now, EventType = "OrganizationCreated"
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
    catch (DbUpdateException ex)
        when (ex.GetBaseException() is SqlException sqlException &&
              (sqlException.Number == 2601 || sqlException.Number == 2627) &&
              sqlException.Message.Contains("IX_Organizations_Slug", StringComparison.OrdinalIgnoreCase))
    {
        return Results.Conflict(new
        {
            message = "An organization with this slug already exists."
        });
    }

    return Results.Created(
        $"/api/organizations/{organization.Id}",
        new
        {
            organization.Id,
            organization.Name,
            organization.Slug,
            membership.Role,
            membership.JoinedAt,
            organization.AllowRegisteredSubmissions,
            organization.SetupCompletedAt,
            organization.CreatedAt
        });
}).WithTags("Organizations").RequireRateLimiting("auth");


// Organization complaint-intake policy. Only organization Owners and Administrators
// may change the public submission surface.
complaints.MapGet("/organizations/{organizationId:int}/complaint-submission-settings", async (
    int organizationId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().Include(m => m.Organization).FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
        m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
    if (membership is null || !OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageOrganization))
        return Results.Forbid();
    return Results.Ok(new
    {
        membership.Organization.AllowRegisteredSubmissions,
        membership.Organization.AllowGuestSubmissions,
        membership.Organization.AllowAnonymousSubmissions,
        membership.Organization.AnonymousRetentionDays
    });
}).WithTags("Complaint Intake");

complaints.MapPut("/organizations/{organizationId:int}/complaint-submission-settings", async (
    int organizationId, UpdateComplaintSubmissionSettingsRequest request, ClaimsPrincipal principal,
    ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.Include(m => m.Organization).FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
        m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
    if (membership is null || !OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageOrganization))
        return Results.Forbid();

    if (request.AllowRegisteredSubmissions is null || request.AllowGuestSubmissions is null)
        return Results.BadRequest(new { message = "Both submission settings must be supplied." });

    if (request.AnonymousRetentionDays is < 1 or > 3650)
        return Results.BadRequest(new { message = "Anonymous retention must be between 1 and 3650 days." });

    membership.Organization.AllowRegisteredSubmissions = request.AllowRegisteredSubmissions.Value;
    membership.Organization.AllowGuestSubmissions = request.AllowGuestSubmissions.Value;
    if (request.AllowAnonymousSubmissions is bool allowAnonymous)
        membership.Organization.AllowAnonymousSubmissions = allowAnonymous;
    if (request.AnonymousRetentionDays is int retentionDays)
        membership.Organization.AnonymousRetentionDays = retentionDays;
    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = organizationId, ActorUserId = userId,
        EventType = "ComplaintSubmissionSettingsUpdated", OccurredAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync(ct);
    return Results.Ok(new
    {
        membership.Organization.AllowRegisteredSubmissions,
        membership.Organization.AllowGuestSubmissions,
        membership.Organization.AllowAnonymousSubmissions,
        membership.Organization.AnonymousRetentionDays
    });
}).WithTags("Complaint Intake");

// Organization membership administration. All mutating operations lock the organization
// row inside a serializable transaction so concurrent membership changes cannot bypass
// ownership and role-delegation invariants.
complaints.MapGet("/organizations/{organizationId:int}/members/{membershipId:int?}", async (
    int organizationId, int? membershipId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var actorUserId)) return Results.Unauthorized();
    var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
        u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
    if (!actorEligible) return Results.Forbid();

    var actorMembership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
        m.Organization.IsActive, ct);
    if (actorMembership is null || !OrganizationRolePermissions.HasPermission(
        actorMembership.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();

    var members = db.OrganizationMemberships.AsNoTracking()
        .Where(m => m.OrganizationId == organizationId)
        .OrderBy(m => m.JoinedAt)
        .Select(m => new
        {
            membershipId = m.Id,
            userId = m.UserId,
            fullName = m.User.FullName,
            email = m.User.Email,
            role = m.Role,
            isActive = m.IsActive,
            joinedAt = m.JoinedAt
        });
    if (membershipId is int id)
    {
        var member = await members.SingleOrDefaultAsync(m => m.membershipId == id, ct);
        return member is null ? Results.NotFound() : Results.Ok(member);
    }

    return Results.Ok(await members.ToListAsync(ct));
}).WithTags("Organization Memberships");

complaints.MapPatch("/organizations/{organizationId:int}/members/{membershipId:int}/role", async (
    int organizationId, int membershipId, UpdateOrganizationMembershipRoleRequest request,
    ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var actorUserId)) return Results.Unauthorized();
    var errors = Validate(request);
    if (errors.Count > 0) return Results.ValidationProblem(errors);
    if (!OrganizationRole.TryNormalize(request.Role, out var requestedRole) ||
        requestedRole is OrganizationRole.Owner or OrganizationRole.LegacyMember)
        return Results.BadRequest(new { message = "The requested role cannot be assigned through this operation." });
    var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
        u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
    if (!actorEligible) return Results.Forbid();

    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    var organization = await db.LockOrganizationAsync(organizationId, ct);
    if (organization is null || !organization.IsActive) return Results.NotFound();
    var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
    if (actor is null || !OrganizationRolePermissions.HasPermission(
        actor.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();
    var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
        m.Id == membershipId && m.OrganizationId == organizationId, ct);
    if (target is null) return Results.NotFound();
    if (!target.IsActive) return Results.Conflict(new { message = "Reactivate the membership before changing its role." });
    if (target.UserId == actorUserId) return Results.Conflict(new { message = "You cannot change your own role. Use ownership transfer where applicable." });
    if (!OrganizationRolePermissions.CanManageRole(actor.Role, target.Role) ||
        !OrganizationRolePermissions.CanManageRole(actor.Role, requestedRole)) return Results.Forbid();
    if (string.Equals(target.Role, requestedRole, StringComparison.OrdinalIgnoreCase))
        return Results.Conflict(new { message = "The member already has this role." });

    var previousRole = target.Role;
    target.Role = requestedRole;
    var now = DateTime.UtcNow;
    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = organizationId, ActorUserId = actorUserId,
        TargetUserId = target.UserId, TargetEmail = target.User.Email,
        EventType = "MembershipRoleChanged", OccurredAt = now
    });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.Ok(new { membershipId = target.Id, target.UserId, previousRole, role = target.Role });
}).WithTags("Organization Memberships");

complaints.MapDelete("/organizations/{organizationId:int}/members/{membershipId:int}", async (
    int organizationId, int membershipId, ClaimsPrincipal principal,
    ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var actorUserId)) return Results.Unauthorized();
    var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
        u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
    if (!actorEligible) return Results.Forbid();

    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    var organization = await db.LockOrganizationAsync(organizationId, ct);
    if (organization is null || !organization.IsActive) return Results.NotFound();
    var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
    if (actor is null || !OrganizationRolePermissions.HasPermission(
        actor.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();
    var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
        m.Id == membershipId && m.OrganizationId == organizationId, ct);
    if (target is null) return Results.NotFound();
    if (!target.IsActive) return Results.Conflict(new { message = "This membership is already inactive." });
    if (target.UserId == actorUserId || !OrganizationRolePermissions.CanManageRole(actor.Role, target.Role))
        return Results.Forbid();

    target.IsActive = false;
    var now = DateTime.UtcNow;
    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = organizationId, ActorUserId = actorUserId,
        TargetUserId = target.UserId, TargetEmail = target.User.Email,
        EventType = "MembershipDeactivated", OccurredAt = now
    });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.NoContent();
}).WithTags("Organization Memberships");

complaints.MapPost("/organizations/{organizationId:int}/members/{membershipId:int}/reactivate", async (
    int organizationId, int membershipId, ClaimsPrincipal principal,
    ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var actorUserId)) return Results.Unauthorized();
    var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
        u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
    if (!actorEligible) return Results.Forbid();

    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    var organization = await db.LockOrganizationAsync(organizationId, ct);
    if (organization is null || !organization.IsActive) return Results.NotFound();
    var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
    if (actor is null || !OrganizationRolePermissions.HasPermission(
        actor.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();
    var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
        m.Id == membershipId && m.OrganizationId == organizationId, ct);
    if (target is null) return Results.NotFound();
    if (target.IsActive) return Results.Conflict(new { message = "This membership is already active." });
    if (target.UserId == actorUserId || !OrganizationRolePermissions.CanManageRole(actor.Role, target.Role))
        return Results.Forbid();
    if (!target.User.IsActive || !target.User.EmailConfirmed)
        return Results.Conflict(new { message = "The account must be active and email-confirmed before reactivation." });

    target.IsActive = true;
    target.JoinedAt = DateTime.UtcNow;
    var now = DateTime.UtcNow;
    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = organizationId, ActorUserId = actorUserId,
        TargetUserId = target.UserId, TargetEmail = target.User.Email,
        EventType = "MembershipReactivated", OccurredAt = now
    });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.NoContent();
}).WithTags("Organization Memberships");

complaints.MapPost("/organizations/{organizationId:int}/ownership/transfer", async (
    int organizationId, TransferOrganizationOwnershipRequest request,
    ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var actorUserId)) return Results.Unauthorized();
    var errors = Validate(request);
    if (errors.Count > 0) return Results.ValidationProblem(errors);
    var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
        u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
    if (!actorEligible) return Results.Forbid();

    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    var organization = await db.LockOrganizationAsync(organizationId, ct);
    if (organization is null || !organization.IsActive) return Results.NotFound();
    var currentOwner = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
    if (currentOwner is null || !string.Equals(currentOwner.Role, OrganizationRole.Owner, StringComparison.Ordinal))
        return Results.Forbid();
    var successor = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
        m.Id == request.TargetMembershipId && m.OrganizationId == organizationId && m.IsActive, ct);
    if (successor is null) return Results.NotFound();
    if (successor.UserId == actorUserId) return Results.BadRequest(new { message = "The current Owner is already the owner." });
    if (!successor.User.IsActive || !successor.User.EmailConfirmed)
        return Results.Conflict(new { message = "The successor account must be active and email-confirmed." });

    // Normalize any pre-existing duplicate active Owners as part of the same
    // transfer so the organization exits this operation with exactly one active Owner.
    var additionalOwners = await db.OrganizationMemberships.Include(m => m.User).Where(m =>
        m.OrganizationId == organizationId && m.IsActive && m.Role == OrganizationRole.Owner &&
        m.UserId != actorUserId && m.UserId != successor.UserId).ToListAsync(ct);
    currentOwner.Role = OrganizationRole.Administrator;
    foreach (var additionalOwner in additionalOwners)
    {
        additionalOwner.Role = OrganizationRole.Administrator;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = actorUserId,
            TargetUserId = additionalOwner.UserId, TargetEmail = additionalOwner.User.Email,
            EventType = "OrganizationOwnershipRoleAdjusted", OccurredAt = DateTime.UtcNow
        });
    }
    successor.Role = OrganizationRole.Owner;
    var now = DateTime.UtcNow;
    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = organizationId, ActorUserId = actorUserId,
        TargetUserId = successor.UserId, TargetEmail = successor.User.Email,
        EventType = "OrganizationOwnershipTransferred", OccurredAt = now
    });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.Ok(new { organizationId, previousOwnerUserId = actorUserId,
        newOwnerUserId = successor.UserId, previousOwnerRole = currentOwner.Role,
        newOwnerRole = successor.Role });
}).WithTags("Organization Memberships");

// Organization membership invitations. The raw bearer token is delivered only by email;
// the database stores a SHA-256 digest and never returns the token from this API.
complaints.MapPost("/organizations/{organizationId:int}/invitations", async (
    int organizationId,
    CreateOrganizationInvitationRequest request,
    ClaimsPrincipal principal,
    ComplaintDbContext db,
    IEmailService emailService,
    IOptions<EmailOptions> emailOptions,
    CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var actorUserId)) return Results.Unauthorized();
    var errors = Validate(request);
    if (errors.Count > 0) return Results.ValidationProblem(errors);

    var actor = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actorUserId, ct);
    if (actor is null || !actor.IsActive || !actor.EmailConfirmed) return Results.Forbid();

    if (!OrganizationRole.TryNormalize(request.Role, out var role) ||
        role == OrganizationRole.Owner || role == OrganizationRole.LegacyMember)
        return Results.BadRequest(new { message = "The requested membership role is not assignable through invitations." });

    var email = request.Email.Trim();
    var normalizedEmail = email.ToUpperInvariant();
    var now = DateTime.UtcNow;
    var token = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
        System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    var tokenHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        Encoding.UTF8.GetBytes(token)));
    var invitation = new OrganizationInvitation
    {
        OrganizationId = organizationId,
        InvitedByUserId = actorUserId,
        Email = email,
        NormalizedEmail = normalizedEmail,
        Role = role,
        TokenHash = tokenHash,
        CreatedAt = now,
        ExpiresAt = now.AddDays(7)
    };

    await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct))
    {
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is not { IsActive: true }) return Results.Forbid();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
            m.Organization.IsActive, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(
            membership.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();

        if (!OrganizationRolePermissions.CanManageRole(membership.Role, role)) return Results.Forbid();

        var duplicate = await db.OrganizationInvitations.AnyAsync(i =>
            i.OrganizationId == organizationId && i.NormalizedEmail == normalizedEmail &&
            i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now, ct);
        if (duplicate) return Results.Conflict(new { message = "A pending invitation already exists for this email address." });

        db.OrganizationInvitations.Add(invitation);
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = actorUserId,
            EventType = "MembershipInvitationCreated",
            TargetEmail = email,
            OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    var baseUrl = emailOptions.Value.VerificationBaseUrl.TrimEnd('/');
    var invitationUrl = $"{baseUrl}/accept-invitation#token={Uri.EscapeDataString(token)}";
    var safeName = HtmlEncoder.Default.Encode(actor.FullName);
    var safeOrgName = HtmlEncoder.Default.Encode((await db.Organizations.AsNoTracking()
        .Where(o => o.Id == organizationId).Select(o => o.Name).SingleAsync(ct)));
    var safeUrl = HtmlEncoder.Default.Encode(invitationUrl);
    try
    {
        await emailService.SendEmailAsync(email, $"Invitation to join {safeOrgName}",
            $"<p>Hello,</p><p>{safeName} has invited you to join <strong>{safeOrgName}</strong> as {HtmlEncoder.Default.Encode(role)}.</p>" +
            $"<p><a href=\"{safeUrl}\">Accept invitation</a></p><p>This invitation expires in 7 days. Sign in with the invited email address and verify it before accepting.</p>", ct);
    }
    catch (Exception) when (!ct.IsCancellationRequested)
    {
        await using var deliveryTransaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockOrganizationAsync(organizationId, ct);
        var invalidatedAt = DateTime.UtcNow;
        var invalidated = await db.OrganizationInvitations
            .Where(i => i.Id == invitation.Id && i.OrganizationId == organizationId &&
                i.AcceptedAt == null && i.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.RevokedAt, invalidatedAt), ct);
        if (invalidated == 0)
            return Results.Accepted();

        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = actorUserId,
            EventType = "MembershipInvitationDeliveryFailed", TargetEmail = email,
            OccurredAt = invalidatedAt
        });
        await db.SaveChangesAsync(ct);
        await deliveryTransaction.CommitAsync(ct);
        return Results.Problem(title: "Invitation could not be delivered.",
            detail: "The invitation was invalidated. Please try again later.", statusCode: 503);
    }

    return Results.Accepted($"/api/organizations/{organizationId}/invitations",
        new { message = "If the address is eligible, an invitation email has been sent.", expiresAt = invitation.ExpiresAt });
}).WithTags("Organization Memberships").RequireRateLimiting("auth");

complaints.MapGet("/organizations/{organizationId:int}/invitations", async (
    int organizationId, bool? includeHistory, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var actorUserId)) return Results.Unauthorized();
    var actorIsEligible = await db.Users.AsNoTracking().AnyAsync(u =>
        u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
    if (!actorIsEligible) return Results.Forbid();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
        m.Organization.IsActive, ct);
    if (membership is null || !OrganizationRolePermissions.HasPermission(
        membership.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();

    var now = DateTime.UtcNow;
    var query = db.OrganizationInvitations.AsNoTracking().Where(i => i.OrganizationId == organizationId);
    if (includeHistory != true)
        query = query.Where(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now);
    query = query.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id);
    if (includeHistory == true) query = query.Take(50);
    var invitations = await query.Select(i => new
    {
        i.Id, i.Email, i.Role, i.CreatedAt, i.ExpiresAt, i.AcceptedAt,
        Status = i.AcceptedAt != null ? "Accepted" : i.RevokedAt != null ? "Revoked" : i.ExpiresAt <= now ? "Expired" : "Pending"
    }).ToListAsync(ct);
    return Results.Ok(invitations);
}).WithTags("Organization Memberships");

complaints.MapDelete("/organizations/{organizationId:int}/invitations/{invitationId:int}", async (
    int organizationId, int invitationId, ClaimsPrincipal principal,
    ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var actorUserId)) return Results.Unauthorized();
    var actorIsEligible = await db.Users.AsNoTracking().AnyAsync(u =>
        u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
    if (!actorIsEligible) return Results.Forbid();
    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var organization = await db.LockOrganizationAsync(organizationId, ct);
    if (organization is not { IsActive: true }) return Results.Forbid();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
        m.Organization.IsActive, ct);
    if (membership is null || !OrganizationRolePermissions.HasPermission(
        membership.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();

    var invitation = await db.OrganizationInvitations.FirstOrDefaultAsync(i =>
        i.Id == invitationId && i.OrganizationId == organizationId &&
        i.AcceptedAt == null && i.RevokedAt == null, ct);
    if (invitation is null) return Results.NotFound();
    if (!OrganizationRolePermissions.CanManageRole(membership.Role, invitation.Role)) return Results.Forbid();
    var now = DateTime.UtcNow;
    invitation.RevokedAt = now;
    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = organizationId, ActorUserId = actorUserId,
        EventType = "MembershipInvitationRevoked", TargetEmail = invitation.Email,
        OccurredAt = now
    });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.NoContent();
}).WithTags("Organization Memberships");

publicIntake.MapPost("/invitations/preview", async (
    AcceptOrganizationInvitationRequest request, HttpContext http, ComplaintDbContext db, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "private, no-store";
    var invitation = await InvitationAccess.Pending(db, request.Token, DateTime.UtcNow).AsNoTracking()
        .Select(i => new { Organization = i.Organization.Name, i.Role, i.NormalizedEmail, i.ExpiresAt })
        .SingleOrDefaultAsync(ct);
    if (invitation is null || !InvitationAccess.TryGetRole(invitation.Role, out var role))
        return Results.NotFound();

    bool? matchesAccount = http.User.Identity?.IsAuthenticated == true
        ? string.Equals(AccountSession.GetUser(http).NormalizedEmail, invitation.NormalizedEmail, StringComparison.Ordinal)
        : null;
    return Results.Ok(new { invitation.Organization, role, invitation.ExpiresAt, matchesAccount });
}).RequireRateLimiting("auth").WithTags("Organization Memberships");

complaints.MapPost("/organizations/invitations/accept", async (
    AcceptOrganizationInvitationRequest request, ClaimsPrincipal principal,
    ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var errors = Validate(request);
    if (errors.Count > 0) return Results.ValidationProblem(errors);
    var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
    if (user is null || !user.IsActive || !user.EmailConfirmed) return Results.Forbid();

    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var now = DateTime.UtcNow;
    var invitation = await InvitationAccess.Pending(db, request.Token, now).FirstOrDefaultAsync(ct);
    if (invitation is null || !string.Equals(user.NormalizedEmail, invitation.NormalizedEmail, StringComparison.Ordinal))
        return Results.BadRequest(new { message = "Invalid or expired invitation." });
    var organization = await db.LockOrganizationAsync(invitation.OrganizationId, ct);
    if (organization is not { IsActive: true }) return Results.Conflict(new { message = "This organization is not accepting memberships." });

    now = DateTime.UtcNow;
    if (!InvitationAccess.TryGetRole(invitation.Role, out var role))
        return Results.BadRequest(new { message = "Invalid or expired invitation." });

    var consumed = await db.OrganizationInvitations.Where(i => i.Id == invitation.Id &&
        i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
        .ExecuteUpdateAsync(setters => setters
            .SetProperty(i => i.AcceptedAt, now)
            .SetProperty(i => i.AcceptedByUserId, userId), ct);
    if (consumed != 1) return Results.Conflict(new { message = "This invitation has already been used." });

    var existing = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
        m.OrganizationId == invitation.OrganizationId && m.UserId == userId, ct);
    if (existing is null)
    {
        db.OrganizationMemberships.Add(new OrganizationMembership
        {
            OrganizationId = invitation.OrganizationId, UserId = userId,
            Role = role, JoinedAt = now, IsActive = true
        });
    }
    else if (existing.IsActive)
    {
        return Results.Conflict(new { message = "You already belong to this organization." });
    }
    else
    {
        existing.Role = role;
        existing.IsActive = true;
        existing.JoinedAt = now;
    }

    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = invitation.OrganizationId, ActorUserId = userId,
        TargetUserId = userId, EventType = existing is null ? "MembershipCreated" : "MembershipReactivated",
        TargetEmail = user.Email, OccurredAt = now
    });
    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = invitation.OrganizationId, ActorUserId = userId, TargetUserId = userId,
        EventType = "MembershipInvitationAccepted", OccurredAt = now
    });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.Ok(new { message = "Invitation accepted.", organizationId = invitation.OrganizationId, role });
}).WithTags("Organization Memberships").RequireRateLimiting("auth");

complaints.MapPost("/organizations/{organizationId:int}/complaints", async (
    int organizationId,
    CreateComplaintRequest request,
    ClaimsPrincipal principal,
    ComplaintDbContext db,
    CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    if (organizationId <= 0) return Results.BadRequest(new { message = "Invalid organization." });
    if (request.Subject is null || request.Description is null ||
        string.IsNullOrWhiteSpace(request.Subject) || string.IsNullOrWhiteSpace(request.Description) ||
        request.Subject.Trim().Length > 200 || request.Description.Trim().Length > 5000)
        return Results.BadRequest(new { message = "Subject (1–200 characters) and description (1–5000 characters) are required." });

    var membership = await db.OrganizationMemberships
        .AsNoTracking()
        .FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId &&
                                  m.IsActive && m.Organization.IsActive && m.Organization.AllowRegisteredSubmissions && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();

    if (request.CategoryId is <= 0 || request.DepartmentId is <= 0)
        return Results.BadRequest(new
        {
            message = "CategoryId and DepartmentId must be positive when supplied."
        });

    if (request.CategoryId is int categoryId &&
        !await db.ComplaintCategories.AsNoTracking().AnyAsync(
            c => c.Id == categoryId &&
                 c.OrganizationId == organizationId &&
                 c.IsActive, ct))
        return Results.BadRequest(new
        {
            message = "Selected category is invalid or inactive."
        });

    if (request.DepartmentId is int departmentId &&
        !await db.OrganizationDepartments.AsNoTracking().AnyAsync(
            d => d.Id == departmentId &&
                 d.OrganizationId == organizationId &&
                 d.IsActive, ct))
        return Results.BadRequest(new
        {
            message = "Selected department is invalid or inactive."
        });

    await using var notificationTransaction = await db.Database.BeginTransactionAsync(ct);
    var organization = await db.LockOrganizationAsync(organizationId, ct);
    if (organization is not { IsActive: true, AllowRegisteredSubmissions: true }) return Results.Forbid();
    var initialState = await ComplaintWorkflowService.GetInitialStateAsync(db, organizationId, ct);

    var complaint = new Complaint
    {
        OrganizationId = organizationId,
        PublicReference = GenerateComplaintReference(),
        CategoryId = request.CategoryId,
        DepartmentId = request.DepartmentId,
        SubmittedByUserId = userId,
        Subject = request.Subject.Trim(),
        Description = request.Description.Trim(),
        CurrentState = initialState,
        Status = initialState.Name,
        SubmittedAt = DateTime.UtcNow
    };

    db.Complaints.Add(complaint);
    await db.SaveChangesAsync(ct);

    await ComplaintNotificationProducer.QueueSubmittedAsync(
        db, complaint, ct);

    await ComplaintManagement.Api.Services.Sla.ComplaintSlaService
        .QueueInitialCycleAsync(db, complaint, ct);

    await db.SaveChangesAsync(ct);
    await notificationTransaction.CommitAsync(ct);

    return Results.Created($"/api/organizations/{organizationId}/complaints/{complaint.Id}",
        new { complaint.Id, complaint.PublicReference, complaint.OrganizationId,
            complaint.CategoryId, complaint.DepartmentId,
            complaint.Subject, complaint.Status, complaint.SubmittedAt });
}).WithTags("Complaints");

// Public intake keeps registered account, guest and anonymous submissions distinct.
// It deliberately returns an opaque reference rather than the sequential database ID.
publicIntake.MapPost("/organizations/{slug}/complaints", async (
    string slug, CreatePublicComplaintRequest request, ClaimsPrincipal principal, HttpContext http,
    ComplaintDbContext db, CancellationToken ct) =>
{
    var subject = request.Subject?.Trim();
    var description = request.Description?.Trim();
    if (string.IsNullOrWhiteSpace(subject) || subject.Length > 200 ||
        string.IsNullOrWhiteSpace(description) || description.Length > 5000)
        return Results.BadRequest(new { message = "Subject (1–200 characters) and description (1–5000 characters) are required." });

    var organization = await db.Organizations.AsNoTracking().FirstOrDefaultAsync(o =>
        o.Slug == slug.ToLowerInvariant() && o.IsActive, ct);
    if (organization is null) return Results.NotFound();

    int? submittedByUserId = null;
    string? guestName = null;
    string? guestEmail = null;
    var mode = request.SubmissionMode?.Trim().ToLowerInvariant() ??
        (http.Request.Headers.ContainsKey("Authorization") ? "registered" : "guest");
    if (mode is not ("registered" or "guest" or "anonymous"))
        return Results.BadRequest(new { message = "SubmissionMode must be registered, guest, or anonymous." });
    if (!AllowsSubmission(organization, mode)) return Results.Forbid();

    if (mode == "registered")
    {
        if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || !user.IsActive || !user.EmailConfirmed) return Results.Forbid();
        submittedByUserId = userId;
    }
    else if (mode == "guest")
    {
        guestName = request.GuestName?.Trim();
        guestEmail = request.GuestEmail?.Trim();
        if (string.IsNullOrWhiteSpace(guestName) || guestName.Length > 200 ||
            string.IsNullOrWhiteSpace(guestEmail) || guestEmail.Length > 320 ||
            !MailAddress.TryCreate(guestEmail, out var parsedEmail) || parsedEmail is null ||
            !string.Equals(parsedEmail.Address, guestEmail, StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { message = "A valid guest name (1–200 characters) and email address are required." });
    }

    if (mode == "anonymous" && (request.GuestName is not null || request.GuestEmail is not null))
        return Results.BadRequest(new { message = "Anonymous submissions must omit the name and email fields." });

    if (request.CategoryId is <= 0 || request.DepartmentId is <= 0)
        return Results.BadRequest(new
        {
            message = "CategoryId and DepartmentId must be positive when supplied."
        });

    if (request.CategoryId is int categoryId &&
        !await db.ComplaintCategories.AsNoTracking().AnyAsync(
            c => c.Id == categoryId &&
                 c.OrganizationId == organization.Id &&
                 c.IsActive, ct))
        return Results.BadRequest(new
        {
            message = "Selected category is invalid or inactive."
        });

    if (request.DepartmentId is int departmentId &&
        !await db.OrganizationDepartments.AsNoTracking().AnyAsync(
            d => d.Id == departmentId &&
                 d.OrganizationId == organization.Id &&
                 d.IsActive, ct))
        return Results.BadRequest(new
        {
            message = "Selected department is invalid or inactive."
        });

    await using var notificationTransaction = await db.Database.BeginTransactionAsync(ct);
    var lockedOrganization = await db.LockOrganizationAsync(organization.Id, ct);
    if (lockedOrganization is not { IsActive: true }) return Results.NotFound();
    if (!AllowsSubmission(lockedOrganization, mode))
        return Results.Forbid();
    var initialState = await ComplaintWorkflowService.GetInitialStateAsync(db, organization.Id, ct);

    var complaint = new Complaint
    {
        OrganizationId = organization.Id,
        PublicReference = GenerateComplaintReference(),
        CategoryId = request.CategoryId,
        DepartmentId = request.DepartmentId,
        SubmittedByUserId = submittedByUserId,
        IsAnonymous = mode == "anonymous",
        GuestName = guestName,
        GuestEmail = guestEmail,
        Subject = subject,
        Description = description,
        CurrentState = initialState,
        Status = initialState.Name,
        SubmittedAt = DateTime.UtcNow
    };
    db.Complaints.Add(complaint);
    string? guestAccessToken = null;
    DateTime? guestAccessExpiresAt = null;
    if (submittedByUserId is null)
    {
        guestAccessToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var guestAccessCreatedAt = DateTime.UtcNow;
        guestAccessExpiresAt = guestAccessCreatedAt.AddDays(complaint.IsAnonymous ? Math.Min(30, lockedOrganization.AnonymousRetentionDays) : 30);
        db.ComplaintGuestAccesses.Add(new ComplaintGuestAccess
        {
            Complaint = complaint,
            TokenHash = PublicComplaintAccess.HashToken(guestAccessToken),
            CreatedAt = guestAccessCreatedAt,
            ExpiresAt = guestAccessExpiresAt.Value
        });
    }
    await db.SaveChangesAsync(ct);

    if (guestAccessToken is not null)
        PublicComplaintAccess.Audit(db, complaint, complaint.IsAnonymous
            ? "AnonymousComplaintAccessCreated" : "GuestComplaintAccessCreated");

    await ComplaintNotificationProducer.QueueSubmittedAsync(
        db, complaint, ct);

    await ComplaintManagement.Api.Services.Sla.ComplaintSlaService
        .QueueInitialCycleAsync(db, complaint, ct);

    await db.SaveChangesAsync(ct);
    await notificationTransaction.CommitAsync(ct);

    http.Response.Headers.CacheControl = "private, no-store";
    return Results.Json(new
    {
        reference = complaint.PublicReference,
        organization = organization.Name,
        complaint.CategoryId,
        complaint.DepartmentId,
        status = PublicComplaintAccess.StatusLabel(initialState.LifecycleStage, initialState.IsInitial),
        complaint.SubmittedAt,
        submissionMode = mode,
        guestAccessToken,
        guestAccessExpiresAt
    }, statusCode: StatusCodes.Status201Created);
}).RequireRateLimiting("public-intake").WithTags("Complaint Intake");

// Guest access uses a separate bearer secret. The public reference is only a locator.
publicIntake.MapGet("/complaints/{reference}/guest", async (
    string reference, HttpContext http, ComplaintDbContext db, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "private, no-store";
    var complaint = await PublicComplaintAccess.CredentialComplaints(reference, http, db).AsNoTracking()
        .Select(c => new
        {
            c.Id, c.OrganizationId, c.IsAnonymous, c.PublicReference, c.Subject, c.Status,
            c.SubmittedAt, c.UpdatedAt, c.ResolvedAt, c.ClosedAt,
            Stage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
            Initial = c.CurrentState != null && c.CurrentState.IsInitial
        }).SingleOrDefaultAsync(ct);
    if (complaint is null) return Results.NotFound();
    await PublicComplaintAccess.AuditAnonymousReadAsync(db, complaint.OrganizationId, complaint.Id, complaint.IsAnonymous, ct);
    return Results.Ok(new { complaint.PublicReference, complaint.Subject, complaint.SubmittedAt, complaint.UpdatedAt,
        Status = PublicComplaintAccess.StatusLabel(complaint.Stage, complaint.Initial,
            complaint.ResolvedAt, complaint.ClosedAt, complaint.Status) });
}).RequireRateLimiting("public-intake").WithTags("Complaint Intake");

complaints.MapGet("/me/complaints/{reference}", async (
    string reference, ClaimsPrincipal principal, HttpContext http, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var record = await db.Complaints.AsNoTracking()
        .Where(c => c.PublicReference == reference && c.SubmittedByUserId == userId &&
            c.SubmittedByUser!.IsActive && c.SubmittedByUser.EmailConfirmed)
        .Select(c => new
        {
            Reference = c.PublicReference, c.Subject, c.Status, c.SubmittedAt, c.UpdatedAt,
            c.ResolvedAt, c.ClosedAt, Stage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
            Initial = c.CurrentState != null && c.CurrentState.IsInitial
        })
        .SingleOrDefaultAsync(ct);
    if (record is null) return Results.NotFound();
    http.Response.Headers.CacheControl = "private, no-store";
    return Results.Ok(new { record.Reference, record.Subject, record.SubmittedAt, record.UpdatedAt,
        Status = PublicComplaintAccess.StatusLabel(record.Stage, record.Initial,
            record.ResolvedAt, record.ClosedAt, record.Status) });
}).WithTags("Complaint Intake");

publicIntake.MapPost("/complaints/{reference}/guest/revoke", async (
    string reference, HttpContext http, ComplaintDbContext db, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "private, no-store";
    var complaint = await PublicComplaintAccess.CredentialComplaints(reference, http, db).AsNoTracking()
        .SingleOrDefaultAsync(ct);
    if (complaint is null) return Results.NotFound();

    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    await db.Complaints.FromSqlInterpolated(
        $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaint.Id} AND [OrganizationId] = {complaint.OrganizationId}")
        .AsNoTracking().SingleAsync(ct);
    var now = DateTime.UtcNow;
    var revoked = await db.ComplaintGuestAccesses
        .Where(a => a.ComplaintId == complaint.Id && a.RevokedAt == null && a.ExpiresAt > now)
        .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.RevokedAt, now), ct);
    if (revoked != 1) return Results.NotFound();
    PublicComplaintAccess.Audit(db, complaint, complaint.IsAnonymous
        ? "AnonymousComplaintAccessRevoked" : "GuestComplaintAccessRevoked");
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.NoContent();
}).RequireRateLimiting("public-intake").WithTags("Complaint Intake");

complaints.MapGet("/organizations/{organizationId:int}/complaints", async (
    int organizationId, int? page, int? pageSize, ClaimsPrincipal principal, HttpContext http,
    ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var requestedPage = page ?? 1;
    var requestedPageSize = pageSize ?? 25;
    if (requestedPage is < 1 or > 1_000_000 || requestedPageSize is < 1 or > 100)
        return Results.BadRequest(new { message = "Page must be between 1 and 1000000, and pageSize between 1 and 100." });
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();

    var query = db.Complaints.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.SubmittedByUserId != userId);
    if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints))
    {
        // Organization-wide complaint visibility.
    }
    else if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
        query = query.Where(c => c.AssignedToUserId == userId);
    else return Results.Forbid();

    http.Response.Headers["X-Total-Count"] = (await query.CountAsync(ct)).ToString();
    var rows = await query.OrderByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id)
        .Skip((requestedPage - 1) * requestedPageSize).Take(requestedPageSize)
        .Select(c => new { c.Id, c.Subject, c.Description, c.Status, c.SubmittedAt, c.UpdatedAt,
            c.PublicReference, c.CategoryId, c.DepartmentId,
            c.AssignedToUserId, AssignedTo = c.AssignedToUser == null ? null : c.AssignedToUser.FullName,
            c.Priority, c.ResolvedAt, c.ResolvedByUserId, c.ResolutionSummary, c.ClosedAt, c.ClosedByUserId,
            c.LastReopenedAt, c.LastReopenedByUserId, WorkflowState = c.CurrentState == null ? null : c.CurrentState.Name,
            LifecycleStage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage })
        .ToListAsync(ct);
    return Results.Ok(rows);
}).WithTags("Complaints");

complaints.MapGet("/organizations/{organizationId:int}/complaints/{complaintId:int}", async (
    int organizationId, int complaintId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();

    var query = db.Complaints.AsNoTracking().Where(c => c.Id == complaintId && c.OrganizationId == organizationId);
    if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints))
    {
        // Organization-wide complaint visibility.
    }
    else if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
        query = query.Where(c => c.AssignedToUserId == userId);
    else if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints))
        query = query.Where(c => c.SubmittedByUserId == userId);
    else return Results.Forbid();

    var canTransition = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TransitionComplaints);
    var canChangePriority = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageComplaintPriority);
    var canAssign = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageAssignments);
    var canWriteStaffMessages = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnAssignedComplaints);
    var canWriteOwnMessages = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnOwnComplaints);

    var complaint = await query.Select(c => new { c.Id, c.OrganizationId, c.Subject, c.Description, c.Status,
        c.SubmittedAt, c.UpdatedAt, c.SubmittedByUserId, c.IsAnonymous, c.AnonymousContentPurgedAt,
        c.PublicReference, c.CategoryId, c.DepartmentId,
        c.AssignedToUserId,
        AssignedTo = c.AssignedToUser == null ? null : c.AssignedToUser.FullName,
        c.Priority, c.ResolvedAt, c.ResolvedByUserId, c.ResolutionSummary, c.ClosedAt, c.ClosedByUserId,
        c.LastReopenedAt, c.LastReopenedByUserId, WorkflowState = c.CurrentState == null ? null : c.CurrentState.Name,
        LifecycleStage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
        CanTransition = canTransition && c.AnonymousContentPurgedAt == null,
        CanChangePriority = canChangePriority && c.AnonymousContentPurgedAt == null,
        CanAssign = canAssign && c.AnonymousContentPurgedAt == null,
        CanWriteStaffMessages = canWriteStaffMessages && c.AnonymousContentPurgedAt == null,
        CanWriteOwnMessages = canWriteOwnMessages && c.SubmittedByUserId == userId,
        AllowedTransitions = db.WorkflowTransitions
            .Where(t => canTransition && c.AnonymousContentPurgedAt == null && t.FromStateId == c.WorkflowStateId &&
                t.ToStateId != t.FromStateId &&
                t.WorkflowDefinition.OrganizationId == organizationId && t.WorkflowDefinition.IsActive &&
                t.FromState.WorkflowDefinitionId == t.WorkflowDefinitionId &&
                t.ToState.WorkflowDefinitionId == t.WorkflowDefinitionId &&
                t.ToState.Name.Length <= 50 &&
                (t.ToState.LifecycleStage != "Closed" || (t.FromState.LifecycleStage == "Resolved" && c.ResolvedAt != null)) &&
                (t.ToState.LifecycleStage != "Resolved" || t.FromState.LifecycleStage != "Closed"))
            .OrderBy(t => t.ToState.DisplayOrder).ThenBy(t => t.ToStateId)
            .Select(t => new
            {
                StateId = t.ToStateId,
                t.ToState.Name,
                t.ToState.LifecycleStage,
                RequiresReason = t.ToState.LifecycleStage == "Active" &&
                    (t.FromState.LifecycleStage == "Resolved" || t.FromState.LifecycleStage == "Closed")
            }).ToList()
    }).FirstOrDefaultAsync(ct);
    return complaint is null ? Results.NotFound() : Results.Ok(complaint);
}).WithTags("Complaints");

complaints.MapPatch("/organizations/{organizationId:int}/complaints/{complaintId:int}/assignment", async (
    int organizationId, int complaintId, UpdateComplaintAssignmentRequest request, ClaimsPrincipal principal,
    ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();
    if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageAssignments))
        return Results.Forbid();
    if (request.Reason?.Length > 500) return Results.BadRequest(new { message = "Assignment reason cannot exceed 500 characters." });

    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    var complaint = await db.Complaints.FromSqlInterpolated(
        $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}")
        .SingleOrDefaultAsync(ct);
    if (complaint is null) return Results.NotFound();
    if (complaint.AnonymousContentPurgedAt != null) return Results.Forbid();

    if (request.AssignedToUserId is int targetUserId)
    {
        if (targetUserId == complaint.SubmittedByUserId)
            return Results.BadRequest(new { message = "A complainant cannot be assigned their own complaint." });
        var target = await db.OrganizationMemberships.AsNoTracking().Where(m =>
            m.OrganizationId == organizationId && m.UserId == targetUserId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed)
            .Select(m => new { m.Role }).SingleOrDefaultAsync(ct);
        if (target is null || !OrganizationRole.TryNormalize(target.Role, out var targetRole) ||
            targetRole != OrganizationRole.ComplaintHandler)
            return Results.BadRequest(new { message = "The assignee must be an active, email-confirmed ComplaintHandler in this organization." });
    }

    var previousAssigneeId = complaint.AssignedToUserId;
    if (previousAssigneeId == request.AssignedToUserId)
        return Results.Conflict(new { message = "The complaint is already assigned to the requested user." });

    var now = DateTime.UtcNow;
    complaint.AssignedToUserId = request.AssignedToUserId;
    complaint.UpdatedAt = now;
    var assignmentHistory = new ComplaintAssignmentHistory
    {
        OrganizationId = organizationId, ComplaintId = complaintId,
        PreviousAssigneeUserId = previousAssigneeId, AssignedToUserId = request.AssignedToUserId,
        AssignedByUserId = userId, Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
        OccurredAt = now
    };
    db.ComplaintAssignmentHistory.Add(assignmentHistory);

    await db.SaveChangesAsync(ct);

    if (request.AssignedToUserId is int assigneeId &&
        assigneeId != userId)
    {
        await ComplaintNotificationProducer.QueueAssignedAsync(
            db, complaint, assigneeId, assignmentHistory.Id, ct);

        await db.SaveChangesAsync(ct);
    }

    await transaction.CommitAsync(ct);
    return Results.Ok(new { complaint.Id, complaint.AssignedToUserId, complaint.UpdatedAt });
}).WithTags("Complaints");

complaints.MapGet("/organizations/{organizationId:int}/complaints/{complaintId:int}/assignment-history", async (
    int organizationId, int complaintId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();
    var canViewAll = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
    var canViewAssigned = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints);
    var canViewOwn = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints);
    var visible = await db.Complaints.AsNoTracking().AnyAsync(c => c.Id == complaintId && c.OrganizationId == organizationId &&
        (canViewAll || (canViewAssigned && c.AssignedToUserId == userId) || (canViewOwn && c.SubmittedByUserId == userId)), ct);
    if (!visible) return Results.NotFound();
    var history = await db.ComplaintAssignmentHistory.AsNoTracking().Where(h => h.OrganizationId == organizationId && h.ComplaintId == complaintId)
        .OrderByDescending(h => h.OccurredAt)
        .Select(h => new { h.Id, h.PreviousAssigneeUserId, PreviousAssignee = h.PreviousAssigneeUserId == null ? null : db.Users.Where(u => u.Id == h.PreviousAssigneeUserId).Select(u => u.FullName).FirstOrDefault(),
            h.AssignedToUserId, AssignedTo = h.AssignedToUserId == null ? null : db.Users.Where(u => u.Id == h.AssignedToUserId).Select(u => u.FullName).FirstOrDefault(),
            h.AssignedByUserId, AssignedBy = db.Users.Where(u => u.Id == h.AssignedByUserId).Select(u => u.FullName).FirstOrDefault(), h.Reason, h.OccurredAt })
        .ToListAsync(ct);
    return Results.Ok(history);
}).WithTags("Complaints");

complaints.MapPatch("/organizations/{organizationId:int}/complaints/{complaintId:int}/status", async (
    int organizationId, int complaintId, UpdateComplaintStatusRequest request,
    ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();
    if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TransitionComplaints))
        return Results.Forbid();
    if (request.TargetStateId is <= 0 ||
        (request.TargetStateId is null && (string.IsNullOrWhiteSpace(request.Status) || request.Status.Trim().Length > 100)) ||
        request.Reason?.Length > 500 || request.ResolutionSummary?.Length > 4000)
        return Results.BadRequest(new { message = "The target state, reason, or resolution summary is invalid." });

    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    var complaintQuery = db.Complaints.FromSqlInterpolated(
        $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}");
    if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints) &&
        OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
        complaintQuery = complaintQuery.Where(c => c.AssignedToUserId == userId);
    var complaint = await complaintQuery.SingleOrDefaultAsync(ct);
    if (complaint is null) return Results.NotFound();
    if (complaint.AnonymousContentPurgedAt != null) return Results.Forbid();
    if (complaint.WorkflowStateId is null) return Results.Conflict(new { message = "Complaint is not linked to a workflow state." });

    var currentState = await db.WorkflowStates.FirstOrDefaultAsync(s =>
        s.Id == complaint.WorkflowStateId && s.WorkflowDefinition.OrganizationId == organizationId && s.WorkflowDefinition.IsActive, ct);
    if (currentState is null) return Results.Conflict(new { message = "Complaint workflow state is invalid or its workflow is inactive." });

    var states = db.WorkflowStates.Where(s => s.WorkflowDefinitionId == currentState.WorkflowDefinitionId);
    var target = request.TargetStateId is int targetStateId
        ? await states.SingleOrDefaultAsync(s => s.Id == targetStateId, ct)
        : (await states.ToListAsync(ct)).FirstOrDefault(s => ComplaintWorkflowService.Normalize(s.Code) == ComplaintWorkflowService.Normalize(request.Status) || ComplaintWorkflowService.Normalize(s.Name) == ComplaintWorkflowService.Normalize(request.Status));
    if (target is null) return Results.BadRequest(new { message = "Target state does not exist in this workflow." });
    if (target.Name.Length > 50)
        return Results.Conflict(new { message = "The target state's display name exceeds the complaint status limit." });
    if (target.Id == currentState.Id) return Results.Conflict(new { message = "Complaint is already in the requested state." });
    var allowed = await db.WorkflowTransitions.AnyAsync(t => t.WorkflowDefinitionId == currentState.WorkflowDefinitionId &&
        t.FromStateId == currentState.Id && t.ToStateId == target.Id, ct);
    if (!allowed) return Results.Conflict(new { message = "Workflow transition is not allowed.", currentState = currentState.Name, requestedState = target.Name });

    var currentStage = ComplaintWorkflowService.Normalize(currentState.LifecycleStage);
    var targetStage = ComplaintWorkflowService.Normalize(target.LifecycleStage);
    if (currentStage is not ("ACTIVE" or "RESOLVED" or "CLOSED"))
        return Results.Conflict(new { message = "The current workflow state has an invalid lifecycle stage." });
    if (targetStage is not ("ACTIVE" or "RESOLVED" or "CLOSED"))
        return Results.Conflict(new { message = "The target workflow state has an invalid lifecycle stage." });
    if (targetStage == "CLOSED" && (currentStage != "RESOLVED" || complaint.ResolvedAt is null))
        return Results.Conflict(new { message = "A complaint must have a recorded resolution before it can be closed." });
    if (targetStage == "RESOLVED" && currentStage == "CLOSED")
        return Results.Conflict(new { message = "A closed complaint must be reopened before it can be resolved again." });
    if (targetStage == "RESOLVED" && string.IsNullOrWhiteSpace(request.ResolutionSummary))
        return Results.BadRequest(new { message = "A resolution summary is required when resolving a complaint." });
    var reopening = (currentStage is "RESOLVED" or "CLOSED") && targetStage == "ACTIVE";
    if (reopening && string.IsNullOrWhiteSpace(request.Reason))
        return Results.BadRequest(new { message = "A reason is required to reopen a complaint." });

    var now = DateTime.UtcNow;
    if (targetStage == "RESOLVED")
    {
        complaint.ResolvedAt = now;
        complaint.ResolvedByUserId = userId;
        complaint.ResolutionSummary = request.ResolutionSummary!.Trim();
        complaint.ClosedAt = null;
        complaint.ClosedByUserId = null;
    }
    else if (targetStage == "CLOSED")
    {
        complaint.ClosedAt = now;
        complaint.ClosedByUserId = userId;
    }
    else if (reopening)
    {
        complaint.LastReopenedAt = now;
        complaint.LastReopenedByUserId = userId;
        complaint.ResolvedAt = null;
        complaint.ResolvedByUserId = null;
        complaint.ResolutionSummary = null;
        complaint.ClosedAt = null;
        complaint.ClosedByUserId = null;
    }

    complaint.WorkflowStateId = target.Id;
    complaint.Status = target.Name;
    complaint.UpdatedAt = now;
    var lifecycleHistory = new ComplaintLifecycleHistory
    {
        OrganizationId = organizationId,
        ComplaintId = complaintId,
        FromWorkflowStateId = currentState.Id,
        ToWorkflowStateId = target.Id,
        ActorUserId = userId,
        EventType = reopening ? "Reopened" : targetStage == "RESOLVED" ? "Resolved" : targetStage == "CLOSED" ? "Closed" : "StateTransition",
        Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
        ResolutionSummary = targetStage == "RESOLVED" ? request.ResolutionSummary!.Trim() : null,
        OccurredAt = now
    };
    db.ComplaintLifecycleHistory.Add(lifecycleHistory);

    await ComplaintManagement.Api.Services.Sla.ComplaintSlaService
        .ApplyWorkflowTransitionAsync(
            db,
            complaint,
            reopening,
            targetStage == "RESOLVED",
            now,
            ct);

    await db.SaveChangesAsync(ct);

    if (complaint.SubmittedByUserId is int complainantId &&
        complainantId != userId)
    {
        await ComplaintNotificationProducer.QueueStatusChangedAsync(
            db, complaint, complainantId, lifecycleHistory.Id, ct);

        await db.SaveChangesAsync(ct);
    }

    await transaction.CommitAsync(ct);
    return Results.Ok(new
    {
        complaint.Id, complaint.Status, WorkflowStateId = target.Id, WorkflowState = target.Name,
        target.LifecycleStage, complaint.Priority, complaint.ResolvedAt, complaint.ResolvedByUserId,
        complaint.ResolutionSummary, complaint.ClosedAt, complaint.ClosedByUserId,
        complaint.LastReopenedAt, complaint.LastReopenedByUserId, complaint.UpdatedAt
    });
}).WithTags("Complaints");

complaints.MapPatch("/organizations/{organizationId:int}/complaints/{complaintId:int}/priority", async (
    int organizationId, int complaintId, UpdateComplaintPriorityRequest request,
    ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();
    if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageComplaintPriority)) return Results.Forbid();
    if (!ComplaintPriority.TryNormalize(request.Priority, out var priority) || request.Reason?.Length > 500)
        return Results.BadRequest(new { message = "Select a valid priority and keep the reason within 500 characters." });

    var priorityIsActive = await db.OrganizationPriorityOptions
        .Where(option => option.OrganizationId == organizationId && option.Priority == priority)
        .Select(option => (bool?)option.IsActive)
        .SingleOrDefaultAsync(ct);
    var query = db.Complaints.FromSqlInterpolated(
        $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}");
    if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints) &&
        OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
        query = query.Where(c => c.AssignedToUserId == userId);
    var complaint = await query.SingleOrDefaultAsync(ct);
    if (complaint is null) return Results.NotFound();
    if (complaint.AnonymousContentPurgedAt != null) return Results.Forbid();
    if (priorityIsActive == false)
        return Results.BadRequest(new { message = "This priority is disabled. Select an active priority." });
    if (complaint.Priority == priority) return Results.Conflict(new { message = "Complaint already has the requested priority." });
    var previous = complaint.Priority;
    var now = DateTime.UtcNow;
    complaint.Priority = priority;
    complaint.UpdatedAt = now;
    db.ComplaintPriorityHistory.Add(new ComplaintPriorityHistory
    {
        OrganizationId = organizationId, ComplaintId = complaintId,
        PreviousPriority = previous, NewPriority = priority, ChangedByUserId = userId,
        Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(), OccurredAt = now
    });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.Ok(new { complaint.Id, complaint.Priority, complaint.UpdatedAt });
}).WithTags("Complaints");

complaints.MapGet("/organizations/{organizationId:int}/complaints/{complaintId:int}/lifecycle-history", async (
    int organizationId, int complaintId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();
    var visible = db.Complaints.AsNoTracking().Where(c => c.Id == complaintId && c.OrganizationId == organizationId);
    if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints))
    {
        if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
            visible = visible.Where(c => c.AssignedToUserId == userId);
        else if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints))
            visible = visible.Where(c => c.SubmittedByUserId == userId);
        else
            return Results.Forbid();
    }
    if (!await visible.AnyAsync(ct)) return Results.NotFound();
    var history = await db.ComplaintLifecycleHistory.AsNoTracking().Where(h => h.OrganizationId == organizationId && h.ComplaintId == complaintId)
        .OrderByDescending(h => h.OccurredAt).ThenByDescending(h => h.Id)
        .Select(h => new { h.Id, h.FromWorkflowStateId, FromState = h.FromWorkflowStateId == null ? null : db.WorkflowStates.Where(s => s.Id == h.FromWorkflowStateId).Select(s => s.Name).FirstOrDefault(),
            h.ToWorkflowStateId, ToState = db.WorkflowStates.Where(s => s.Id == h.ToWorkflowStateId).Select(s => s.Name).FirstOrDefault(),
            h.ActorUserId, Actor = db.Users.Where(u => u.Id == h.ActorUserId).Select(u => u.FullName).FirstOrDefault(),
            h.EventType, h.Reason, h.ResolutionSummary, h.OccurredAt })
        .ToListAsync(ct);
    return Results.Ok(history);
}).WithTags("Complaints");

complaints.MapGet("/organizations/{organizationId:int}/complaints/{complaintId:int}/priority-history", async (
    int organizationId, int complaintId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();
    var canViewAll = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
    var canViewAssigned = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints);
    var canViewOwn = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints);
    var visible = await db.Complaints.AsNoTracking().AnyAsync(c => c.Id == complaintId && c.OrganizationId == organizationId &&
        (canViewAll || (canViewAssigned && c.AssignedToUserId == userId) || (canViewOwn && c.SubmittedByUserId == userId)), ct);
    if (!visible) return Results.NotFound();
    var history = await db.ComplaintPriorityHistory.AsNoTracking().Where(h => h.OrganizationId == organizationId && h.ComplaintId == complaintId)
        .OrderByDescending(h => h.OccurredAt).ThenByDescending(h => h.Id)
        .Select(h => new { h.Id, h.PreviousPriority, h.NewPriority, h.ChangedByUserId,
            ChangedBy = db.Users.Where(u => u.Id == h.ChangedByUserId).Select(u => u.FullName).FirstOrDefault(), h.Reason, h.OccurredAt })
        .ToListAsync(ct);
    return Results.Ok(history);
}).WithTags("Complaints");

complaints.MapGet("/organizations/{organizationId:int}/workflows", async (
    int organizationId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();

    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
        m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);

    if (membership is null)
        return Results.Forbid();

    if (!OrganizationRolePermissions.HasPermission(
        membership.Role, OrganizationPermission.ConfigureWorkflows))
        return Results.Forbid();

    var intakeWorkflowId = await ComplaintWorkflowService.InitialStates(db, organizationId)
        .Select(s => (int?)s.WorkflowDefinitionId).FirstOrDefaultAsync(ct);
    var definitions = await db.WorkflowDefinitions.AsNoTracking()
        .Where(w => w.OrganizationId == organizationId)
        .OrderBy(w => w.Name)
        .Select(w => new
        {
            w.Id,
            w.Name,
            w.IsActive,
            w.IsPublished,
            IsCurrentIntake = w.Id == intakeWorkflowId,
            w.CreatedAt,
            States = db.WorkflowStates.AsNoTracking()
                .Where(s => s.WorkflowDefinitionId == w.Id)
                .OrderBy(s => s.DisplayOrder)
                .ThenBy(s => s.Id)
                .Select(s => new
                {
                    s.Id,
                    s.Name,
                    s.Code,
                    s.IsInitial,
                    s.IsFinal,
                    s.LifecycleStage,
                    s.DisplayOrder
                }).ToList(),
            Transitions = db.WorkflowTransitions.AsNoTracking()
                .Where(t => t.WorkflowDefinitionId == w.Id)
                .OrderBy(t => t.Name)
                .Select(t => new
                {
                    t.Id,
                    t.Name,
                    t.FromStateId,
                    FromState = t.FromState.Name,
                    t.ToStateId,
                    ToState = t.ToState.Name
                }).ToList()
        })
        .ToListAsync(ct);

    return Results.Ok(definitions);
}).WithTags("Workflows");

complaints.MapPatch("/organizations/{organizationId:int}/workflows/states/{stateId:int}/lifecycle-stage", async (
    int organizationId, int stateId, UpdateWorkflowStateLifecycleStageRequest request,
    ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
    if (membership is null) return Results.Forbid();
    if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ConfigureWorkflows)) return Results.Forbid();
    var stage = request.LifecycleStage?.Trim().ToLowerInvariant();
    if (stage is not ("active" or "resolved" or "closed"))
        return Results.BadRequest(new { message = "Lifecycle stage must be Active, Resolved, or Closed." });
    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    if (await db.LockOrganizationAsync(organizationId, ct) is not { IsActive: true }) return Results.Forbid();
    // Lock complaints before workflow states, matching the complaint-transition endpoint's lock order.
    // This prevents a concurrent transition from entering the state while its meaning changes.
    var complaintsInState = await db.Complaints.FromSqlInterpolated(
        $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] = {organizationId} AND [WorkflowStateId] = {stateId}")
        .ToListAsync(ct);
    var state = await db.WorkflowStates.FromSqlInterpolated(
        $"SELECT s.* FROM [WorkflowStates] AS s WITH (UPDLOCK, HOLDLOCK) INNER JOIN [WorkflowDefinitions] AS w ON w.[Id] = s.[WorkflowDefinitionId] WHERE s.[Id] = {stateId} AND w.[OrganizationId] = {organizationId}")
        .SingleOrDefaultAsync(ct);
    if (state is null) return Results.NotFound();
    if (await db.WorkflowDefinitions.AnyAsync(w => w.Id == state.WorkflowDefinitionId && w.IsPublished, ct))
        return Results.Conflict(new { message = "Published workflow states are immutable. Publish a revision to make changes." });
    if (complaintsInState.Count > 0 || await db.ComplaintLifecycleHistory.AnyAsync(h =>
        h.OrganizationId == organizationId && (h.FromWorkflowStateId == stateId || h.ToWorkflowStateId == stateId), ct))
        return Results.Conflict(new { message = "A workflow state's lifecycle stage cannot be changed after complaints have entered that state." });
    var previousStage = state.LifecycleStage;
    state.LifecycleStage = char.ToUpperInvariant(stage[0]) + stage[1..];
    db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
    {
        OrganizationId = organizationId, ActorUserId = userId,
        EventType = "WorkflowStateLifecycleStageUpdated", OccurredAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.Ok(new { state.Id, state.Name, state.Code, PreviousLifecycleStage = previousStage, state.LifecycleStage });
}).WithTags("Workflows");


// Complaint communication. Staff endpoints return internal notes only to authorized staff.
complaints.MapGet("/organizations/{organizationId:int}/complaints/{complaintId:int}/messages", async (
    int organizationId, int complaintId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
        m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
    if (membership is null) return Results.Forbid();
    var complaint = await db.Complaints.AsNoTracking().FirstOrDefaultAsync(c =>
        c.Id == complaintId && c.OrganizationId == organizationId, ct);
    if (complaint is null) return Results.NotFound();
    var canViewAll = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
    var canViewAssigned = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints)
        && complaint.AssignedToUserId == userId;
    var canViewOwn = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints)
        && complaint.SubmittedByUserId == userId;
    if (!canViewAll && !canViewAssigned && !canViewOwn) return Results.Forbid();

    var query = db.ComplaintMessages.AsNoTracking().Where(m =>
        m.OrganizationId == organizationId && m.ComplaintId == complaintId);
    if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnAssignedComplaints) ||
        (!canViewAll && !canViewAssigned))
        query = query.Where(m => m.MessageType != "InternalNote");
    var rows = await query.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
        .Select(m => new { m.Id, m.MessageType, m.Body, m.CreatedAt,
            Author = m.AuthorUserId == null ? m.GuestAuthorName : db.Users.Where(u => u.Id == m.AuthorUserId).Select(u => u.FullName).FirstOrDefault() })
        .ToListAsync(ct);
    return Results.Ok(rows);
}).WithTags("Complaint Communication");

complaints.MapPost("/organizations/{organizationId:int}/complaints/{complaintId:int}/messages", async (
    int organizationId, int complaintId, CreateComplaintMessageRequest request, ClaimsPrincipal principal,
    ComplaintDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
    var body = request.Body?.Trim();
    if (string.IsNullOrWhiteSpace(body) || body.Length > 5000)
        return Results.BadRequest(new { message = "Message body must contain 1–5000 characters." });
    var type = request.MessageType?.Trim();
    if (type is not ("PublicReply" or "InternalNote" or "ComplainantResponse"))
        return Results.BadRequest(new { message = "MessageType must be PublicReply, InternalNote, or ComplainantResponse." });

    var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
        m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
        m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
    if (membership is null) return Results.Forbid();
    // Lock the complaint before checking assignment and SLA state.
    // Workflow transitions use the same complaint-first lock order.
    await using var messageTransaction =
        await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);

    var complaint = await db.Complaints.FromSqlInterpolated(
        $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}")
        .SingleOrDefaultAsync(ct);

    if (complaint is null) return Results.NotFound();
    if (complaint.AnonymousContentPurgedAt != null) return Results.Forbid();

    var isStaff = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnAssignedComplaints);
    var isAdmin = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
    var isAssignedHandler = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints)
        && complaint.AssignedToUserId == userId;
    var isOwnComplainant = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnOwnComplaints)
        && complaint.SubmittedByUserId == userId;

    if (type == "ComplainantResponse")
    {
        if (!isOwnComplainant) return Results.Forbid();
    }
    else
    {
        if (!isStaff || (!isAdmin && !isAssignedHandler)) return Results.Forbid();
        if (membership.Role.Equals("Complainant", StringComparison.OrdinalIgnoreCase)) return Results.Forbid();
    }

    var now = DateTime.UtcNow;
    var message = new ComplaintMessage { OrganizationId = organizationId, ComplaintId = complaintId,
        AuthorUserId = userId, MessageType = type, Body = body, CreatedAt = now };
    db.ComplaintMessages.Add(message);
    complaint.UpdatedAt = now;

    if (type == "PublicReply")
    {
        await ComplaintManagement.Api.Services.Sla.ComplaintSlaService
            .RecordFirstResponseAsync(
                db, organizationId, complaintId, now, ct);
    }

    await db.SaveChangesAsync(ct);
    await messageTransaction.CommitAsync(ct);

    var authorName = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).SingleAsync(ct);
    return Results.Created($"/api/organizations/{organizationId}/complaints/{complaintId}/messages/{message.Id}",
        new { message.Id, message.MessageType, message.Body, message.CreatedAt, Author = authorName });
}).WithTags("Complaint Communication");

// Complainant-facing communication: guest token or the authenticated original submitter.
publicIntake.MapGet("/complaints/{reference}/messages", async (
    string reference, HttpContext http, ComplaintDbContext db, CancellationToken ct) =>
{
    var complaint = await PublicComplaintAccess.VisibleComplaints(reference, http, db)
        .AsNoTracking().SingleOrDefaultAsync(ct);
    if (complaint is null) return Results.NotFound();
    http.Response.Headers.CacheControl = "private, no-store";
    await PublicComplaintAccess.AuditAnonymousReadAsync(db, complaint.OrganizationId, complaint.Id, complaint.IsAnonymous, ct);
    var rows = await db.ComplaintMessages.AsNoTracking()
        .Where(m => m.ComplaintId == complaint.Id && m.OrganizationId == complaint.OrganizationId &&
            (m.MessageType == "PublicReply" || m.MessageType == "ComplainantResponse"))
        .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
        .Select(m => new { m.Id, m.MessageType, m.Body, m.CreatedAt,
            Author = m.AuthorUserId == null ? m.GuestAuthorName : db.Users.Where(u => u.Id == m.AuthorUserId).Select(u => u.FullName).FirstOrDefault() })
        .ToListAsync(ct);
    return Results.Ok(rows);
}).RequireRateLimiting("public-intake").WithTags("Complaint Communication");

publicIntake.MapPost("/complaints/{reference}/messages", async (
    string reference, CreateComplaintMessageRequest request, HttpContext http,
    ComplaintDbContext db, CancellationToken ct) =>
{
    var body = request.Body?.Trim();
    if (string.IsNullOrWhiteSpace(body) || body.Length > 5000)
        return Results.BadRequest(new { message = "Message body must contain 1–5000 characters." });
    if (!string.IsNullOrWhiteSpace(request.MessageType) && request.MessageType != "ComplainantResponse")
        return Results.BadRequest(new { message = "Complainants may only submit ComplainantResponse messages." });
    var visible = await PublicComplaintAccess.VisibleComplaints(reference, http, db).AsNoTracking()
        .Select(c => new { c.Id, c.OrganizationId }).SingleOrDefaultAsync(ct);
    if (visible is null) return Results.NotFound();

    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    await db.Complaints.FromSqlInterpolated(
        $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {visible.Id} AND [OrganizationId] = {visible.OrganizationId}")
        .AsNoTracking().SingleAsync(ct);
    var complaint = await PublicComplaintAccess.VisibleComplaints(reference, http, db).SingleOrDefaultAsync(ct);
    if (complaint is null) return Results.NotFound();
    var authorUserId = complaint.SubmittedByUserId;
    var authorName = await db.Users.AsNoTracking().Where(u => u.Id == authorUserId)
        .Select(u => u.FullName).SingleOrDefaultAsync(ct);
    var guestName = authorUserId is null ? complaint.GuestName : null;
    var now = DateTime.UtcNow;
    var message = new ComplaintMessage { OrganizationId = complaint.OrganizationId, ComplaintId = complaint.Id,
        AuthorUserId = authorUserId, GuestAuthorName = guestName, MessageType = "ComplainantResponse", Body = body, CreatedAt = now };
    db.ComplaintMessages.Add(message);
    complaint.UpdatedAt = now;
    if (complaint.IsAnonymous)
        PublicComplaintAccess.Audit(db, complaint, "AnonymousComplaintResponseCreated");
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    http.Response.Headers.CacheControl = "private, no-store";
    return Results.Created($"/api/public/complaints/{reference}/messages/{message.Id}",
        new { message.Id, message.MessageType, message.Body, message.CreatedAt, Author = authorName ?? guestName });
}).RequireRateLimiting("public-intake").WithTags("Complaint Communication");

app.Run();

static string GenerateComplaintReference() =>
    "CMP-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

static bool AllowsSubmission(Organization organization, string mode) => mode switch
{
    "registered" => organization.AllowRegisteredSubmissions,
    "guest" => organization.AllowGuestSubmissions,
    "anonymous" => organization.AllowAnonymousSubmissions,
    _ => false
};

static async Task SendVerificationEmailAsync(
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
static async Task SendExistingAccountNoticeAsync(
    string recipient, IEmailService emailService, EmailOptions emailOptions, CancellationToken ct)
{
    var safeUrl = HtmlEncoder.Default.Encode($"{emailOptions.VerificationBaseUrl.TrimEnd('/')}/login");
    await emailService.SendEmailAsync(recipient, "Your Complaint Management System account",
        "<p>Someone tried to register with this email address, which already has an account. Nothing was changed.</p>" +
        $"<p>If this was you, <a href=\"{safeUrl}\">go to the sign-in page</a>. " +
        "You can request a new verification email or reset your password there.</p>" +
        "<p>If this was not you, you can ignore this message.</p>", ct);
}

static bool TryGetUserId(ClaimsPrincipal principal, out int userId) =>
    int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out userId);

static Dictionary<string, string[]> Validate<T>(T request) where T : class
{
    var results = new List<ValidationResult>();
    Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);
    return results
        .SelectMany(r => r.MemberNames.DefaultIfEmpty(string.Empty).Select(member =>
            (member, message: r.ErrorMessage ?? "Invalid value.")))
        .GroupBy(x => x.member)
        .ToDictionary(g => g.Key, g => g.Select(x => x.message).ToArray());
}

// Exposes the top-level application entry point to integration tests.
public partial class Program { }
