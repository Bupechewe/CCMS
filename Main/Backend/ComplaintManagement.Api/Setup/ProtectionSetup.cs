using ComplaintManagement.Api.Middleware;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;

namespace ComplaintManagement.Api.Setup;

/// <summary>Trusted proxy headers, security headers, HSTS and response compression.</summary>
internal static class ProtectionSetup
{
    internal static void AddCcmsProtection(this WebApplicationBuilder builder)
    {
        // Responses do not say which server software answered.
        builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
        AddProxyHeaders(builder.Services);

        builder.Services.AddOptions<Microsoft.AspNetCore.HttpsPolicy.HstsOptions>().Configure<IConfiguration>(
            (options, configuration) =>
                options.MaxAge = TimeSpan.FromDays(Math.Max(1, configuration.GetValue("Security:HstsMaxAgeDays", 30))));

        // Endpoints marked [SensitiveResponse] are excluded; see that attribute for the reason.
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["application/problem+json"]);
        });
    }

    /// <summary>
    /// Off unless "ForwardedHeaders:KnownProxies" or "ForwardedHeaders:KnownNetworks" lists a proxy.
    /// Only listed proxies may tell the API the client's address and scheme.
    /// </summary>
    private static void AddProxyHeaders(IServiceCollection services) =>
        services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var proxies = List(configuration, "ForwardedHeaders:KnownProxies");
            var networks = List(configuration, "ForwardedHeaders:KnownNetworks");
            if (proxies.Length == 0 && networks.Length == 0) return;

            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = Math.Max(1, configuration.GetValue("ForwardedHeaders:ForwardLimit", 1));
            // The built-in loopback trust is dropped: only what is configured counts.
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var proxy in proxies)
                options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
            foreach (var network in networks)
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        });

    private static string[] List(IConfiguration configuration, string key) =>
        (configuration.GetSection(key).Get<string[]>() ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).ToArray();

    internal static void UseCcmsProxyHeaders(this WebApplication app)
    {
        var enabled = app.Configuration.GetSection("ForwardedHeaders:KnownProxies").GetChildren()
            .Concat(app.Configuration.GetSection("ForwardedHeaders:KnownNetworks").GetChildren())
            .Any(entry => !string.IsNullOrWhiteSpace(entry.Value));
        if (enabled) app.UseForwardedHeaders();
    }

    internal static void UseCcmsTransportProtection(this WebApplication app)
    {
        if (app.Environment.IsProduction()) app.UseHsts();
        app.UseHttpsRedirection();
        app.Use(SecurityHeaders.InvokeAsync);
        app.UseResponseCompression();
    }
}
