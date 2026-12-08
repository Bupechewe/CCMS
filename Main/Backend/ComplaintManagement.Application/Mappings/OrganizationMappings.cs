using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Domain.Entities;

namespace ComplaintManagement.Application.Mappings;

public static class OrganizationMappings
{
    public static SlaPolicyResponse ToResponse(this OrganizationSlaPolicy p) => new(
        p.Id, p.OrganizationId, p.IsActive, p.ResponseTargetMinutes, p.ResolutionTargetMinutes,
        "UTC calendar minutes", p.CreatedAt, p.UpdatedAt);

    public static OrganizationProfileResponse ToProfileResponse(this Organization o) =>
        new(o.Name, o.Slug, o.Description, o.Website, o.PublicContactEmail);

    public static PriorityOptionResponse[] ToResponses(this IEnumerable<OrganizationPriorityOption> options) =>
        options.OrderBy(option => option.DisplayOrder)
            .Select(o => new PriorityOptionResponse(o.Priority, o.Label, o.Description, o.DisplayOrder, o.IsActive))
            .ToArray();
}
