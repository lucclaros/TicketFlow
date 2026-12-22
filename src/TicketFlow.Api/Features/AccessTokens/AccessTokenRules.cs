using TicketFlow.Api.Features.Tickets;

namespace TicketFlow.Api.Features.AccessTokens;

/// <summary>
/// What a request authenticated by an access token may reach, decided in one place for every endpoint.
/// Tokens are read-only and opt-in: only <c>GET</c> endpoints marked with
/// <see cref="AccessTokenScopeAttribute"/> accept them, with that scope, and only while the token's user
/// is support staff, as AI features are staff-only in v1 (AD-02, AD-04). Every write stays cookie-only,
/// behind antiforgery, so a token can never change anything.
/// </summary>
public static class AccessTokenRules
{
    public static IApplicationBuilder UseAccessTokenRules(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (Refusal(context) is { } refusal)
            {
                if (refusal.Code == "insufficient_scope")
                {
                    context.Response.Headers.WWWAuthenticate =
                        $"Bearer error=\"insufficient_scope\", scope=\"{refusal.Scope}\"";
                }

                await Results.Problem(
                        title: refusal.Title,
                        statusCode: StatusCodes.Status403Forbidden,
                        extensions: new Dictionary<string, object?> { ["code"] = refusal.Code })
                    .ExecuteAsync(context);
                return;
            }

            await next(context);
        });

    private static (string Code, string Title, string? Scope)? Refusal(HttpContext context)
    {
        if (context.User.Identity is not
            { IsAuthenticated: true, AuthenticationType: AccessTokenAuthenticationHandler.SchemeName })
        {
            return null;
        }

        var scope = context.GetEndpoint()?.Metadata.GetMetadata<AccessTokenScopeAttribute>()?.Scope;
        if (scope is null || !HttpMethods.IsGet(context.Request.Method))
        {
            return ("access_token_not_accepted", "This endpoint does not accept access tokens.", null);
        }

        if (!context.User.HasClaim(AccessTokenClaims.Scope, scope))
        {
            return ("insufficient_scope", $"The access token does not have the {scope} scope.", scope);
        }

        if (!context.User.ToActor().IsSupportStaff)
        {
            return ("staff_only", "Access tokens work only for support staff.", null);
        }

        return null;
    }
}
