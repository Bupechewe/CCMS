using ComplaintManagement.Infrastructure;
using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Api.Middleware;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Attachments;
using ComplaintManagement.Infrastructure.Data;
using ComplaintManagement.Application;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Infrastructure.Email;
using System.Net.Mail;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ComplaintDatabase")
    ?? throw new InvalidOperationException("Database connection string is missing.");
builder.Services.AddInfrastructure(connectionString);
builder.Services.AddApplication();
builder.Services.AddScoped<ICursorProtector, DataProtectionCursorProtector>();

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
builder.Services.AddControllers(options =>
{
    // Request validation stays in the handlers; MVC only reports body and query binding failures (400).
    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
    options.ModelValidatorProviders.Clear();
});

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
builder.Services.Configure<AttachmentStorageOptions>(builder.Configuration.GetSection("AttachmentStorage"));
builder.Services.Configure<AnonymousRetentionOptions>(builder.Configuration.GetSection("AnonymousRetention"));
builder.Services.Configure<ReportingOptions>(builder.Configuration.GetSection("Reporting"));
builder.Services.AddHostedService<AttachmentRetentionWorker>();
builder.Services.AddHostedService<AnonymousComplaintRetentionWorker>();
builder.Services.AddHostedService<ComplaintManagement.Api.HostedServices.NotificationDeliveryWorker>();
builder.Services.AddHostedService<ComplaintManagement.Api.HostedServices.SlaEscalationWorker>();

var app = builder.Build();
_ = app.Services.GetRequiredService<IAttachmentStorage>(); // Fail fast if private storage is misconfigured.

// One-off maintenance: `-- --clean-stored-photos [--apply]` cleans old photos and exits without serving requests.
if (await ComplaintManagement.Infrastructure.Jobs.StoredPhotoCleanupCommand.RunIfRequestedAsync(app.Services, args, Console.Out))
    return;

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Request pipeline. The order matters:
//   1. Exception handler: turns unhandled errors into problem details without exposing internals.
//   2. HTTPS redirection and routing: routing must run before CORS, authentication and the boundary check.
//   3. CORS: only the configured frontend origins.
//   4. Authentication, then rate limiting, then authorization.
//   5. Complaint boundary: blocks a submitter from working a complaint they raised, and blocks changes
//      to anonymous complaints whose content has been purged. It reads the route values from step 2.
//   6. Controllers.
app.UseExceptionHandler();

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors("ConfiguredFrontend");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.Use(OrganizationComplaintBoundary.InvokeAsync);
app.MapControllers();

app.Run();

// Exposes the top-level application entry point to integration tests.
public partial class Program { }
