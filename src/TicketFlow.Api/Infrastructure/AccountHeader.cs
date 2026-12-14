using System.Security.Claims;

namespace TicketFlow.Api.Infrastructure;

/// <summary>
/// Names the account a response was produced for. Reads are authorized by the cookie alone, which
/// another tab can change, so the web app checks this before showing private data.
/// </summary>
public static class AccountHeader
{
    public const string Name = "X-TicketFlow-Account";

    public static IApplicationBuilder UseAccountHeader(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } id)
            {
                context.Response.Headers[Name] = id;
            }

            return next(context);
        });
}
