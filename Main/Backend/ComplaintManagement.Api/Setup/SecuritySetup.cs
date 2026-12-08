using ComplaintManagement.Api.Security;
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
        AddJwt(builder.Services, builder.Configuration);
        AddCors(builder.Services);
        builder.Services.AddAuthorization();
    }

    private static void AddIdentity(IServiceCollection services)
    {
        services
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
