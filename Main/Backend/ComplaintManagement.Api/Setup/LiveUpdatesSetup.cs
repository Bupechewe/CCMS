using ComplaintManagement.Api.Filters;
using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Api.LiveUpdates;
using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace ComplaintManagement.Api.Setup;

internal static class LiveUpdatesSetup
{
    internal static void AddCcmsLiveUpdates(this WebApplicationBuilder builder)
    {
        // Clients only send two small numbers.
        builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 4 * 1024);
        builder.Services.AddSingleton<LiveConnections>();
        builder.Services.AddSingleton<LiveConnectionGuard>();
        builder.Services.AddSingleton<LiveSignalQueue>();
        builder.Services.AddSingleton<ILiveSignals>(provider => provider.GetRequiredService<LiveSignalQueue>());
        builder.Services.AddHostedService<LiveSignalDispatcher>();
        builder.Services.AddHostedService<LiveSessionCheckWorker>();
    }

    // The address sits under /api so that the proxy, content security policy and API headers cover it.
    internal static void MapCcmsLiveUpdates(this WebApplication app) =>
        app.MapHub<LiveHub>(LiveHub.Path, options => options.CloseOnAuthenticationExpiration = true)
            .RequireRateLimiting("live")
            .WithMetadata(new SensitiveResponseAttribute());

    /// <summary>
    /// A browser cannot set headers on a WebSocket, so SignalR sends the token in the query string. It is
    /// accepted there for the live connection only. The request log records route templates, never queries.
    /// </summary>
    internal static Task ReadHubToken(MessageReceivedContext context)
    {
        var token = context.Request.Query["access_token"];
        if (token.Count == 1 && context.Request.Path.StartsWithSegments(LiveHub.Path))
            context.Token = token;
        return Task.CompletedTask;
    }
}
