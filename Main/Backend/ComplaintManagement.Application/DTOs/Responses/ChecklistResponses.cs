namespace ComplaintManagement.Application.DTOs.Responses;

/// <summary>One step of a first-use checklist. A manual step is ticked by the person; the others tick themselves.</summary>
public sealed record ChecklistStepResponse(string Key, string Title, string Help, bool Done, bool Manual);

public sealed record ChecklistResponse(
    string Role, string Title, bool Dismissed, IReadOnlyList<ChecklistStepResponse> Steps);
