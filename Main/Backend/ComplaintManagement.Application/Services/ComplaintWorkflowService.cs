using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services;

public static class ComplaintWorkflowService
{
    public sealed record DraftState(string Key, string Name, string Code, string Stage, bool IsInitial);
    public sealed record DraftEdge(string From, string To, string? Name = null);
    public sealed record Draft(string Name, List<DraftState> States, List<DraftEdge> Edges);

    private static readonly Draft Standard = new("Standard complaint workflow",
    [
        new("submitted", "Submitted", "SUBMITTED", "Active", true),
        new("progress", "In progress", "IN_PROGRESS", "Active", false),
        new("resolved", "Resolved", "RESOLVED", "Resolved", false),
        new("closed", "Closed", "CLOSED", "Closed", false)
    ],
    [
        new("submitted", "progress", "Start work"),
        new("submitted", "resolved", "Resolve"),
        new("progress", "resolved", "Resolve"),
        new("resolved", "closed", "Close"),
        new("resolved", "progress", "Reopen"),
        new("closed", "progress", "Reopen")
    ]);

    public static IQueryable<WorkflowState> InitialStates(IApplicationDbContext db, int organizationId) =>
        db.WorkflowStates
            .Where(s => s.IsInitial && s.LifecycleStage == "Active" && s.Name.Length <= 50 &&
                s.WorkflowDefinition.OrganizationId == organizationId && s.WorkflowDefinition.IsActive &&
                !db.WorkflowStates.Any(other => other.WorkflowDefinitionId == s.WorkflowDefinitionId &&
                    other.IsInitial && other.Id != s.Id))
            .OrderByDescending(s => s.WorkflowDefinition.IsIntakeDefault)
            .ThenBy(s => s.WorkflowDefinitionId);

    // Intake and publishing both hold the organization row lock while selecting or creating a workflow.
    public static async Task<WorkflowState> GetInitialStateAsync(
        IApplicationDbContext db, int organizationId, CancellationToken ct)
    {
        var existing = await InitialStates(db, organizationId).FirstOrDefaultAsync(ct);
        if (existing is not null)
            return existing;

        var (_, initial) = await AddPublishedWorkflowAsync(db, organizationId, Standard, ct);
        return initial;
    }

    public static (Draft? Draft, string? Error) Validate(PublishWorkflowRequest request)
    {
        if (request.UseStandard) return (Standard, null);
        var name = request.Name?.Trim();
        if (name is null || name.Length is < 2 or > 160)
            return (null, "Enter a workflow name between 2 and 160 characters.");
        if (request.States is not { Count: >= 2 and <= 30 } || request.Transitions is not { Count: >= 1 and <= 200 })
            return (null, "A workflow needs 2–30 states and 1–200 transitions.");

        var states = new Dictionary<string, DraftState>(StringComparer.Ordinal);
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in request.States)
        {
            var key = input?.Key?.Trim();
            var label = input?.Name?.Trim();
            var stage = input?.LifecycleStage;
            if (key is null || key.Length is < 1 or > 64 || label is null || label.Length is < 1 or > 50 ||
                stage is not ("Active" or "Resolved" or "Closed"))
                return (null, "Every state needs a name of up to 50 characters and a valid lifecycle stage.");
            var code = Normalize(label);
            if (code.Length == 0 || !codes.Add(code) || !states.TryAdd(key, new(key, label, code, stage, input!.IsInitial)))
                return (null, "Choose distinct state names containing letters or digits.");
        }

        var initials = states.Values.Where(state => state.IsInitial).ToList();
        if (initials.Count != 1 || initials[0].Stage != "Active")
            return (null, "Choose exactly one Active state as the starting point.");
        if (!states.Values.Any(state => state.Stage == "Resolved"))
            return (null, "Include at least one Resolved state.");

        var edges = new HashSet<(string From, string To)>();
        var outgoing = states.Keys.ToDictionary(key => key, _ => new List<string>());
        var incoming = states.Keys.ToDictionary(key => key, _ => new List<string>());
        foreach (var input in request.Transitions)
        {
            var from = input?.FromKey?.Trim();
            var to = input?.ToKey?.Trim();
            if (from is null || to is null || !states.TryGetValue(from, out var source) || !states.TryGetValue(to, out var target))
                return (null, "Every transition must connect two workflow states.");
            if (from == to || !edges.Add((from, to)))
                return (null, "Transitions must connect different states and cannot be duplicated.");
            if (target.Stage == "Closed" && source.Stage != "Resolved")
                return (null, "A complaint can enter a Closed state only from a Resolved state.");
            if (source.Stage == "Closed" && target.Stage == "Resolved")
                return (null, "A closed complaint must reopen to an Active state before it can be resolved again.");

            outgoing[from].Add(to);
            incoming[to].Add(from);
        }

        if (Reachable(outgoing, [initials[0].Key]).Count != states.Count)
            return (null, "Every state must be reachable from the starting state.");
        var canResolve = Reachable(incoming, states.Values.Where(state => state.Stage == "Resolved").Select(state => state.Key));
        if (states.Values.Any(state => state.Stage == "Active" && !canResolve.Contains(state.Key)))
            return (null, "Every Active state needs a path to a Resolved state.");

        return (new Draft(name, states.Values.ToList(), edges.Select(edge => new DraftEdge(edge.From, edge.To)).ToList()), null);
    }

    public static async Task<(WorkflowDefinition Workflow, WorkflowState Initial)> AddPublishedWorkflowAsync(
        IApplicationDbContext db, int organizationId, Draft draft, CancellationToken ct)
    {
        await db.WorkflowDefinitions.Where(w => w.OrganizationId == organizationId && w.IsIntakeDefault)
            .ExecuteUpdateAsync(updates => updates.SetProperty(w => w.IsIntakeDefault, false), ct);

        var name = draft.Name;
        for (var suffix = 2; await db.WorkflowDefinitions.AnyAsync(
            w => w.OrganizationId == organizationId && w.Name == name, ct); suffix++)
        {
            name = $"{draft.Name} ({suffix})";
        }

        var workflow = new WorkflowDefinition
        {
            OrganizationId = organizationId,
            Name = name,
            IsPublished = true,
            IsIntakeDefault = true
        };
        var states = draft.States.Select((state, order) => new
        {
            state.Key,
            Entity = new WorkflowState
            {
                WorkflowDefinition = workflow,
                Name = state.Name,
                Code = state.Code,
                LifecycleStage = state.Stage,
                IsInitial = state.IsInitial,
                IsFinal = state.Stage == "Closed",
                DisplayOrder = order
            }
        }).ToDictionary(state => state.Key, state => state.Entity);
        db.WorkflowStates.AddRange(states.Values);
        db.WorkflowTransitions.AddRange(draft.Edges.Select(edge => new WorkflowTransition
        {
            WorkflowDefinition = workflow,
            FromState = states[edge.From],
            ToState = states[edge.To],
            Name = edge.Name ?? $"Move to {states[edge.To].Name}"
        }));
        return (workflow, states.Values.Single(state => state.IsInitial));
    }

    public static string Normalize(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static HashSet<string> Reachable(Dictionary<string, List<string>> graph, IEnumerable<string> starting)
    {
        var reached = new HashSet<string>();
        var pending = new Queue<string>(starting);
        while (pending.TryDequeue(out var current))
        {
            if (!reached.Add(current)) continue;
            foreach (var next in graph[current]) pending.Enqueue(next);
        }
        return reached;
    }
}
