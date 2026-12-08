using ComplaintManagement.Api.Setup;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Infrastructure.Jobs;

var builder = WebApplication.CreateBuilder(args);

builder.AddCcmsLogging();
builder.AddCcmsApplication();
builder.AddCcmsKeyStorage();
builder.AddCcmsSecurity();
builder.AddCcmsRateLimiting();
builder.AddCcmsProtection();
builder.AddCcmsHealth();
builder.AddCcmsControllersAndErrors();
builder.AddCcmsLiveUpdates();
builder.AddCcmsApiDocs();

var app = builder.Build();
_ = app.Services.GetRequiredService<IAttachmentStorage>(); // Fail fast if private storage is misconfigured.

// One-off maintenance: `-- --clean-stored-photos [--apply]` cleans old photos and exits without serving requests.
if (await StoredPhotoCleanupCommand.RunIfRequestedAsync(app.Services, args, Console.Out))
    return;

app.WarnIfKeysAreNotPersisted();

// The middleware order is documented in Setup/PipelineSetup.cs.
app.UseCcmsPipeline();

app.Run();

// Exposes the top-level application entry point to integration tests.
public partial class Program { }
