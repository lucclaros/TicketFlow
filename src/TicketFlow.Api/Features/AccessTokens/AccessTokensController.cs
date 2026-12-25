using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AccessTokens;

public sealed record CreateAccessTokenRequest(
    string? Name,
    string[]? Scopes,
    [Required, Range(1, AccessTokenService.MaxPersonalDays)] int? ExpiresInDays);

/// <summary>A personal token, without its value, which nobody can read again.</summary>
public sealed record AccessTokenResponse(
    Guid Id,
    string Name,
    string[] Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    bool Expired);

/// <summary>The only answer that carries a token's value.</summary>
public sealed record AccessTokenCreatedResponse(Guid Id, string Token, DateTimeOffset ExpiresAt)
{
    // Keeps the value out of anything that prints the object, such as a log message.
    public override string ToString() => $"Access token {Id}";
}

/// <summary>
/// A person's own personal access tokens, for support staff (AD-02). These endpoints take a session only:
/// a token can neither read nor create nor revoke tokens.
/// </summary>
[ApiController]
[Route("api/access-tokens")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccessTokensController(AppDbContext database, AccessTokenService tokens, TimeProvider clock)
    : ControllerBase
{
    /// <summary>Returns the user's tokens that were not revoked, expired ones included, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<AccessTokenResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<AccessTokenResponse[]> List(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var now = clock.GetUtcNow();
        return await database.AccessTokens
            .Where(t => t.UserId == userId && t.Kind == AccessTokenKind.Personal && t.RevokedAt == null)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Select(t => new AccessTokenResponse(
                t.Id, t.Name!, t.Scopes, t.CreatedAt, t.ExpiresAt, t.ExpiresAt <= now))
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>Creates a token for the user. Its value is in this answer and nowhere else.</summary>
    [HttpPost]
    [ProducesResponseType<AccessTokenCreatedResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AccessTokenCreatedResponse>> Create(
        CreateAccessTokenRequest request, CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > AccessToken.NameMaxLength || KbFiles.HasUnsafeCharacter(name))
        {
            ModelState.AddModelError(
                "name",
                $"The name must have 1 to {AccessToken.NameMaxLength} characters, and no line breaks or control characters.");
        }

        if (request.Scopes is not { Length: > 0 } scopes || !scopes.All(AccessTokenScopes.All.Contains))
        {
            ModelState.AddModelError("scopes", $"Choose at least one of: {string.Join(", ", AccessTokenScopes.All)}.");
            scopes = [];
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var created = await tokens.CreatePersonalAsync(
            User.GetUserId(), name, scopes, TimeSpan.FromDays(request.ExpiresInDays!.Value), cancellationToken);

        return created is null
            ? this.Coded(
                StatusCodes.Status409Conflict,
                "access_token_limit",
                $"You already have {AccessTokenService.MaxPersonalPerUser} tokens. Revoke one first.")
            : StatusCode(
                StatusCodes.Status201Created,
                new AccessTokenCreatedResponse(created.Id, created.Token, created.ExpiresAt));
    }

    /// <summary>Revokes one of the user's tokens, which stops working at once.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken cancellationToken) =>
        await tokens.RevokePersonalAsync(User.GetUserId(), id, cancellationToken) > 0
            ? NoContent()
            : this.Coded(StatusCodes.Status404NotFound, "access_token_not_found", "Access token not found.");

    /// <summary>Revokes all of the user's personal tokens at once. The tokens of their AI runs are not among them.</summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RevokeAll(CancellationToken cancellationToken)
    {
        await tokens.RevokePersonalAsync(User.GetUserId(), tokenId: null, cancellationToken);
        return NoContent();
    }
}
