using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.AccessTokens;

/// <summary>Claims that only principals authenticated by an access token carry.</summary>
public static class AccessTokenClaims
{
    public const string TokenId = "ticketflow:token_id";

    public const string Kind = "ticketflow:token_kind";

    public const string Scope = "ticketflow:scope";

    public const string RunId = "ticketflow:run_id";
}

/// <summary>
/// Authenticates <c>Authorization: Bearer &lt;access token&gt;</c>. Every request reads the token's state
/// and the user's current role from the database, so revocation, expiry and a change of role apply at
/// once (AD-02). The principal carries the user's ID and role, never their email.
/// </summary>
public sealed class AccessTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AppDbContext database,
    TimeProvider clock)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AccessToken";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!TryReadBearerToken(Request, out var presented))
        {
            return Request.Headers.Authorization.Count == 0
                ? AuthenticateResult.NoResult()
                : AuthenticateResult.Fail("The Authorization header does not carry one bearer access token.");
        }

        var hash = AccessTokenService.Hash(presented);
        var now = clock.GetUtcNow();
        var token = await database.AccessTokens
            .Where(t => t.Hash == hash && t.RevokedAt == null && t.ExpiresAt > now)
            .Select(t => new
            {
                t.Id,
                t.UserId,
                t.Kind,
                t.Scopes,
                t.RunId,
                RoleCount = database.UserRoles.Count(userRole => userRole.UserId == t.UserId),
                Role = database.UserRoles
                    .Where(userRole => userRole.UserId == t.UserId)
                    .Join(database.Roles, userRole => userRole.RoleId, role => role.Id, (_, role) => role.Name)
                    .FirstOrDefault(),
            })
            .SingleOrDefaultAsync(Context.RequestAborted);

        // One answer for unknown, expired and revoked tokens, so a caller cannot tell them apart.
        if (token is null)
        {
            return AuthenticateResult.Fail("The access token is not valid.");
        }

        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, token.UserId.ToString()),
            new(AccessTokenClaims.TokenId, token.Id.ToString()),
            new(AccessTokenClaims.Kind, token.Kind.ToString()),
            .. token.Scopes.Select(scope => new Claim(AccessTokenClaims.Scope, scope)),
        ];

        // Every account has exactly one role. One that does not gets no role, and so no access.
        if (token is { RoleCount: 1, Role: { } role })
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        if (token.RunId is { } runId)
        {
            claims.Add(new Claim(AccessTokenClaims.RunId, runId.ToString()));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        // RFC 6750: an error code only when a bearer token was presented.
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = TryReadBearerToken(Request, out _)
            ? "Bearer error=\"invalid_token\""
            : "Bearer";

        return Task.CompletedTask;
    }

    private static bool TryReadBearerToken(HttpRequest request, [NotNullWhen(true)] out string? token)
    {
        token = null;

        // Two Authorization headers are not one credential.
        if (request.Headers.Authorization is not [{ } header]
            || !AuthenticationHeaderValue.TryParse(header, out var value)
            || !string.Equals(value.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(value.Parameter))
        {
            return false;
        }

        token = value.Parameter;
        return true;
    }
}
