using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.DataProtection;

namespace ComplaintManagement.Api.Security;

public sealed class DataProtectionPayloadProtector(IDataProtectionProvider provider) : IPayloadProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("CCMS.Idempotency.v1");

    public string Protect(string value) => _protector.Protect(value);
    public string Unprotect(string value) => _protector.Unprotect(value);
}
