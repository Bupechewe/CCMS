using System.Security.Cryptography;
using System.Text;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;

namespace ComplaintManagement.Api.Setup;

/// <summary>Accounts, tokens, cross-origin access and authorization.</summary>
internal static class SecuritySetup
{
    internal const string CorsPolicy = "ConfiguredFrontend";

    internal static void AddCcmsSecurity(this WebApplicationBuilder builder)
    {
        AddIdentity(builder.Services);
        AddSecretHashing(builder);
        builder.Services.AddSingleton<SignInThrottle>();
        AddJwt(builder.Services, builder.Configuration);
        AddCors(builder.Services);
        builder.Services.AddAuthorization(options => options.AddPolicy(PlatformAccess.Policy,
            policy => policy.RequireAuthenticatedUser().RequireClaim(PlatformAccess.Claim, "true")));
    }

    private static void AddIdentity(IServiceCollection services)
    {
        services
            .AddIdentityCore<User>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = AccountSecurityRules.MinimumPasswordLength;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.MaxFailedAccessAttempts = AccountSecurityRules.MaximumFailedSignIns;
                options.Lockout.DefaultLockoutTimeSpan = AccountSecurityRules.LockoutDuration;
                options.Lockout.AllowedForNewUsers = true;
                options.SignIn.RequireConfirmedEmail = true;
            })
            .AddRoles<IdentityRole<int>>()
            .AddEntityFrameworkStores<ComplaintDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        services.Configure<DataProtectionTokenProviderOptions>(options =>
            options.TokenLifespan = TimeSpan.FromHours(24));
    }

    private static void AddJwt(IServiceCollection services, IConfiguration configuration)
    {
        var jwtSigningKey = configuration["Jwt:SigningKey"]
            ?? throw new InvalidOperationException("JWT signing key is missing.");
        var jwtIssuer = configuration["Jwt:Issuer"]
            ?? throw new InvalidOperationException("JWT issuer is missing.");
        var jwtAudience = configuration["Jwt:Audience"]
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

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = LiveUpdatesSetup.ReadHubToken,
                    OnTokenValidated = AccountSession.ValidateAsync
                };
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
    }

    /// <summary>
    /// "Security:CodeHashKey" (Base64, at least 32 bytes) keys the hashes of emailed codes, backup codes and
    /// refresh tokens; "Security:PreviousCodeHashKeys" lists replaced keys. Production must set it. Elsewhere a
    /// missing key is derived from the sign-in signing key.
    /// </summary>
    private static void AddSecretHashing(WebApplicationBuilder builder)
    {
        var production = builder.Environment.IsProduction();
        builder.Services.AddOptions<SecretHashOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                var configured = configuration["Security:CodeHashKey"];
                options.Key = !string.IsNullOrWhiteSpace(configured) ? DecodeKey(configured)
                    : production ? throw new InvalidOperationException("Security:CodeHashKey is required in production.")
                    : HKDF.DeriveKey(HashAlgorithmName.SHA256, DecodeKey(configuration["Jwt:SigningKey"]!), 32,
                        info: Encoding.UTF8.GetBytes("CCMS.CodeHash.v1"));
                foreach (var previous in configuration.GetSection("Security:PreviousCodeHashKeys").Get<string[]>() ?? [])
                    if (!string.IsNullOrWhiteSpace(previous)) options.PreviousKeys.Add(DecodeKey(previous));
            })
            .ValidateOnStart();
    }

    private static byte[] DecodeKey(string value)
    {
        try
        {
            var bytes = Convert.FromBase64String(value);
            if (bytes.Length >= 32) return bytes;
        }
        catch (FormatException)
        {
        }

        throw new InvalidOperationException("Secret hashing keys must be Base64 and contain at least 32 bytes.");
    }

    // Resolve frontend origins through DI when CORS options are configured.
    // This includes configuration overrides supplied by integration-test hosts.
    private static void AddCors(IServiceCollection services)
    {
        services.AddCors();
        services
            .AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
            .Configure<IConfiguration, IHostEnvironment>(
                (options, configuration, environment) =>
                {
                    var allowedOrigins = configuration
                        .GetSection("Cors:AllowedOrigins")
                        .Get<string[]>() ?? [];

                    foreach (var origin in allowedOrigins)
                    {
                        if (!Uri.TryCreate(origin, UriKind.Absolute, out var parsed) ||
                            (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp) ||
                            !string.Equals(origin, parsed.GetLeftPart(UriPartial.Authority),
                                StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException(
                                "CORS origins must be valid HTTP(S) origins without paths.");
                        }

                        if (!environment.IsDevelopment() && parsed.Scheme != Uri.UriSchemeHttps)
                        {
                            throw new InvalidOperationException("Production CORS origins must use HTTPS.");
                        }
                    }

                    options.AddPolicy(CorsPolicy, policy => policy
                        .WithOrigins(allowedOrigins)
                        .AllowAnyHeader()
                        .AllowAnyMethod()
                        .WithExposedHeaders(Middleware.CorrelationId.Header, "Idempotency-Replayed"));
                });
    }
}
