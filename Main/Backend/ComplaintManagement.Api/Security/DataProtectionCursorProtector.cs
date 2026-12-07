using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.DataProtection;

namespace ComplaintManagement.Api.Security;

/// <summary>Cursor protection backed by ASP.NET Core data protection, with the timeline's own purpose string.</summary>
public sealed class DataProtectionCursorProtector(IDataProtectionProvider provider) : ICursorProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("CCMS.PublicComplaintTimeline.v1");

    public string Protect(string value) => _protector.Protect(value);
    public string Unprotect(string value) => _protector.Unprotect(value);
}
