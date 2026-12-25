using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;

namespace TicketFlow.Api.Features.GitHubIssues;

/// <summary>
/// Where GitHub says what happens to the issues (AD-13). It has no session: the signature of the body, with a secret
/// that only GitHub and this API have, is what lets a request in, and nothing is read before it is checked.
/// </summary>
[ApiController]
[Route("api/integrations/github/webhook")]
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed class GitHubWebhookController(
    AppDbContext database, IOptions<GitHubOptions> options, TimeProvider clock) : ControllerBase
{
    /// <summary>An issue's text has 65,536 characters at most, and the rest of the event is small.</summary>
    public const int MaxBodyBytes = 1024 * 1024;

    private const string SignaturePrefix = "sha256=";

    /// <summary>Receives a delivery. One that says nothing new about a ticket's issue is accepted and ignored.</summary>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult> Receive(CancellationToken cancellationToken)
    {
        var github = options.Value;
        if (!github.AcceptsWebhooks)
        {
            return NotFound();
        }

        if (await ReadBodyAsync(cancellationToken) is not { } body)
        {
            return this.Coded(
                StatusCodes.Status413PayloadTooLarge, "github_delivery_too_large", "The delivery is too large.");
        }

        if (!IsSigned(body, Request.Headers["X-Hub-Signature-256"], github.WebhookSecret!))
        {
            return this.Coded(
                StatusCodes.Status401Unauthorized, "github_signature_invalid", "The signature is missing or wrong.");
        }

        if (!Guid.TryParseExact(Request.Headers["X-GitHub-Delivery"], "D", out var delivery))
        {
            return this.Coded(
                StatusCodes.Status400BadRequest, "github_delivery_invalid", "The delivery has no valid ID.");
        }

        // GitHub sends a ping when the webhook is made, and the other events if somebody chose them.
        if (Request.Headers["X-GitHub-Event"] != "issues")
        {
            return NoContent();
        }

        IssuesEvent? received;
        try
        {
            received = JsonSerializer.Deserialize<IssuesEvent>(body);
        }
        catch (JsonException)
        {
            received = null;
        }

        if (received is null)
        {
            return this.Coded(
                StatusCodes.Status400BadRequest, "github_delivery_invalid", "The delivery is not a valid event.");
        }

        if (!github.IsRepository(received.Repository?.FullName))
        {
            return this.Coded(
                StatusCodes.Status403Forbidden, "github_repository_not_accepted", "The event is of another repository.");
        }

        if (received is { Action: "closed" or "reopened", Issue: { Number: > 0 } state })
        {
            await FollowAsync(delivery, github.Repository!, state, cancellationToken);
        }

        return NoContent();
    }

    /// <summary>The delivery's ID, the state and the note are stored together, or GitHub can send it again.</summary>
    private async Task FollowAsync(
        Guid delivery, string repository, GitHubIssueState state, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);

        // The same delivery twice at once waits here, and then finds that it was handled.
        var isNew = await database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "GitHubDeliveries" ("Id", "ReceivedAt") VALUES ({delivery}, {now}) ON CONFLICT DO NOTHING
            """,
            cancellationToken) == 1;
        if (!isNew)
        {
            return;
        }

        var before = now - GitHubDelivery.Kept;
        await database.GitHubDeliveries.Where(d => d.ReceivedAt < before).ExecuteDeleteAsync(cancellationToken);

        var name = repository.ToLowerInvariant();
        var issues = await database.GitHubIssues
            .FromSql(
                $"""
                SELECT * FROM "GitHubIssues" WHERE lower("Repository") = {name} AND "Number" = {state.Number} FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        if (issues is [var issue])
        {
            GitHubIssueStore.Follow(database, issue, state, now);
            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The bytes as they came, or null when there are too many.</summary>
    private async Task<byte[]?> ReadBodyAsync(CancellationToken cancellationToken)
    {
        if (Request.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        using var body = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await Request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (body.Length + read > MaxBodyBytes)
            {
                return null;
            }

            body.Write(buffer, 0, read);
        }

        return body.ToArray();
    }

    /// <summary>Whether the header is the HMAC-SHA256 of these bytes. It compares in constant time.</summary>
    public static bool IsSigned(ReadOnlySpan<byte> body, string? signature, string secret)
    {
        if (signature is null
            || !signature.StartsWith(SignaturePrefix, StringComparison.Ordinal)
            || signature.Length != SignaturePrefix.Length + (2 * HMACSHA256.HashSizeInBytes))
        {
            return false;
        }

        Span<byte> given = stackalloc byte[HMACSHA256.HashSizeInBytes];
        if (Convert.FromHexString(signature.AsSpan(SignaturePrefix.Length), given, out _, out _)
            != System.Buffers.OperationStatus.Done)
        {
            return false;
        }

        Span<byte> expected = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body, expected);
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    private sealed record IssuesEvent(
        [property: JsonPropertyName("action")] string? Action,
        [property: JsonPropertyName("issue")] GitHubIssueState? Issue,
        [property: JsonPropertyName("repository")] EventRepository? Repository);

    private sealed record EventRepository([property: JsonPropertyName("full_name")] string? FullName);
}
