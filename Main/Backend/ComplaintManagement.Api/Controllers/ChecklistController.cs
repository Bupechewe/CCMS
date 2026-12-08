using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Filters;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.Checklists;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

/// <summary>The signed-in account's first-use checklists.</summary>
[ApiController]
[Route("api/me/checklist")]
[Authorize]
[NoStoreResponse]
[AllowPlatformAccount]
public sealed class ChecklistController(IChecklistService checklists) : ControllerBase
{
    /// <summary>One checklist for each kind of role the account holds, with progress.</summary>
    /// <remarks>Access: Any signed-in account; only its own.</remarks>
    [ProducesResponseType<IReadOnlyList<ChecklistResponse>>(200)]
    [HttpGet]
    public async Task<IResult> Get(CancellationToken ct) =>
        Results.Ok(await checklists.GetAsync(AccountSession.GetUser(HttpContext), ct));

    /// <summary>Tick or untick a step the system cannot detect.</summary>
    /// <remarks>Access: Any signed-in account; only its own.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(404, "application/problem+json")]
    [HttpPut("{role}/steps/{step}")]
    public async Task<IResult> SetStep(string role, string step, [FromBody] ChecklistStepRequest request, CancellationToken ct) =>
        (await checklists.SetStepAsync(AccountSession.GetUser(HttpContext), role, step, request.Done, ct)).ToHttpResult();

    /// <summary>Hide a checklist.</summary>
    /// <remarks>Access: Any signed-in account; only its own.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(404, "application/problem+json")]
    [HttpPost("{role}/dismiss")]
    public async Task<IResult> Dismiss(string role, CancellationToken ct) =>
        (await checklists.DismissAsync(AccountSession.GetUser(HttpContext), role, ct)).ToHttpResult();

    /// <summary>Show a checklist again from the start.</summary>
    /// <remarks>Access: Any signed-in account; only its own.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(404, "application/problem+json")]
    [HttpPost("{role}/replay")]
    public async Task<IResult> Replay(string role, CancellationToken ct) =>
        (await checklists.ReplayAsync(AccountSession.GetUser(HttpContext), role, ct)).ToHttpResult();
}
