
using ComplaintManagement.Domain.Entities;

namespace ComplaintManagement.Application.Common;

public sealed class ComplaintCohortFilters
{
    public string? Status { get; init; }
    public string? Priority { get; init; }
    public int? DepartmentId { get; init; }
    public int? CategoryId { get; init; }
    public int? HandlerId { get; init; }

    internal bool IsValid => Status?.Length is not > 50 &&
        (Priority is null || ComplaintPriority.TryNormalize(Priority, out _)) &&
        DepartmentId is not < 0 && CategoryId is not < 0 && HandlerId is not < 0;

    internal IQueryable<Complaint> Apply(IQueryable<Complaint> complaints)
    {
        if (Status?.Trim() is { Length: > 0 } status)
            complaints = complaints.Where(c => c.Status == status);
        if (ComplaintPriority.TryNormalize(Priority, out var priority))
            complaints = complaints.Where(c => c.Priority == priority);
        if (DepartmentId is int departmentId)
            complaints = complaints.Where(c => c.DepartmentId == (departmentId == 0 ? null : (int?)departmentId));
        if (CategoryId is int categoryId)
            complaints = complaints.Where(c => c.CategoryId == (categoryId == 0 ? null : (int?)categoryId));
        if (HandlerId is int handlerId)
            complaints = complaints.Where(c => c.AssignedToUserId == (handlerId == 0 ? null : (int?)handlerId));
        return complaints;
    }
}
