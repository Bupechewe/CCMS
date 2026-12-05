using Microsoft.AspNetCore.Mvc.Filters;

namespace ComplaintManagement.Api.Filters;

/// <summary>Marks responses as private and not cacheable, for account data.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class NoStoreResponseAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context) =>
        context.HttpContext.Response.Headers.CacheControl = "private, no-store";
}
