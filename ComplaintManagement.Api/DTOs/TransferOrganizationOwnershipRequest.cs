using System.ComponentModel.DataAnnotations;

namespace ComplaintManagement.Api.DTOs;

public sealed class TransferOrganizationOwnershipRequest
{
    [Range(1, int.MaxValue)]
    public int TargetMembershipId { get; set; }
}
