namespace ComplaintManagement.Application.DTOs;

public sealed class CreateBackupCodesRequest
{
    public string CurrentPassword { get; set; } = string.Empty;
}

public class RecoverStartRequest
{
    public string Email { get; set; } = string.Empty;
    public string BackupCode { get; set; } = string.Empty;
    public string NewEmail { get; set; } = string.Empty;
}

public sealed class RecoverCompleteRequest : RecoverStartRequest
{
    public string EmailCode { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
    public string ConfirmPassword { get; set; } = string.Empty;
}
