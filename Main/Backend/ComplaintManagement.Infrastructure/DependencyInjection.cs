using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Infrastructure.Attachments;
using ComplaintManagement.Infrastructure.Data;
using ComplaintManagement.Infrastructure.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ComplaintManagement.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the database, e-mail delivery and private attachment storage.
    /// Option binding (EmailOptions, AttachmentStorageOptions) stays in the API host.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<ComplaintDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<ComplaintDbContext>());
        services.AddTransient<IEmailService, MailKitEmailService>();
        services.AddSingleton<IAttachmentStorage, LocalAttachmentStorage>();
        return services;
    }
}
