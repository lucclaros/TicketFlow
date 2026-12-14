using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace TicketFlow.Api.Infrastructure;

/// <summary>
/// Requires an antiforgery token on every request that can change state. Applied globally, so new
/// endpoints are protected without opting in.
/// </summary>
public sealed class AntiforgeryFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        {
            return;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            var problem = new ProblemDetails
            {
                Title = "The antiforgery token is missing or invalid.",
                Status = StatusCodes.Status400BadRequest,
            };
            problem.Extensions["code"] = "antiforgery_failed";
            context.Result = new BadRequestObjectResult(problem);
        }
    }
}
