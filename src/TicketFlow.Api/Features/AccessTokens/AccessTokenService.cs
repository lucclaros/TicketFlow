using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.AccessTokens;

/// <summary>A token as created: the only moment its value exists outside the client that receives it.</summary>
public sealed class CreatedAccessToken(Guid id, string token, DateTimeOffset expiresAt)
{
    public Guid Id { get; } = id;

    /// <summary>The bearer value. Only its hash is stored, so it cannot be shown again.</summary>
    public string Token { get; } = token;

    public DateTimeOffset ExpiresAt { get; } = expiresAt;

    // Keeps the value out of anything that prints the object, such as a log message.
    public override string ToString() => $"Access token {Id}";
}

/// <summary>
/// Creates and revokes access tokens. Who may create one is the caller's decision: runs are started by
/// staff (T-013), and personal tokens are created by staff, for themselves (T-031).
/// </summary>
public sealed class AccessTokenService(AppDbContext database, TimeProvider clock)
{
    // The prefixes tell the two kinds apart at a glance and let secret scanners recognize the tokens.
    private const string DelegatedPrefix = "tfd_";
    private const string PersonalPrefix = "tfp_";

    /// <summary>The longest life of a personal token. A forgotten one stops working by itself.</summary>
    public const int MaxPersonalDays = 90;

    /// <summary>How many personal tokens a user can have, expired ones included until they revoke them.</summary>
    public const int MaxPersonalPerUser = 20;

    public Task<CreatedAccessToken> CreateDelegatedAsync(
        Guid userId,
        Guid runId,
        IReadOnlyCollection<string> scopes,
        TimeSpan lifetime,
        CancellationToken cancellationToken) =>
        CreateAsync(userId, AccessTokenKind.Delegated, name: null, runId, scopes, lifetime, cancellationToken);

    /// <summary>Returns null when the user already has <see cref="MaxPersonalPerUser"/> tokens.</summary>
    public async Task<CreatedAccessToken?> CreatePersonalAsync(
        Guid userId,
        string name,
        IReadOnlyCollection<string> scopes,
        TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > AccessToken.NameMaxLength)
        {
            throw new ArgumentException(
                $"A personal token needs a name of 1 to {AccessToken.NameMaxLength} characters.", nameof(name));
        }

        if (lifetime > TimeSpan.FromDays(MaxPersonalDays))
        {
            throw new ArgumentOutOfRangeException(
                nameof(lifetime), $"A personal token lives at most {MaxPersonalDays} days.");
        }

        // One at a time for each user, so that two requests together cannot pass the limit.
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "AspNetUsers" WHERE "Id" = {userId} FOR NO KEY UPDATE""", cancellationToken);
        if (await PersonalOf(userId).CountAsync(cancellationToken) >= MaxPersonalPerUser)
        {
            return null;
        }

        var created = await CreateAsync(
            userId, AccessTokenKind.Personal, name.Trim(), runId: null, scopes, lifetime, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return created;
    }

    /// <summary>Revokes one token. Returns false when it does not exist or was already revoked.</summary>
    public async Task<bool> RevokeAsync(Guid tokenId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var revoked = await database.AccessTokens
            .Where(t => t.Id == tokenId && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, now), cancellationToken);

        return revoked > 0;
    }

    /// <summary>
    /// Revokes one personal token of this user, or all of them without an ID. Returns how many it revoked:
    /// none when the token is someone else's.
    /// </summary>
    public Task<int> RevokePersonalAsync(Guid userId, Guid? tokenId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var tokens = PersonalOf(userId);
        if (tokenId is { } id)
        {
            tokens = tokens.Where(t => t.Id == id);
        }

        return tokens.ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, now), cancellationToken);
    }

    /// <summary>Revokes the tokens of a run, when it ends or is found orphaned at startup (T-013).</summary>
    public Task<int> RevokeForRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return database.AccessTokens
            .Where(t => t.RunId == runId && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, now), cancellationToken);
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private IQueryable<AccessToken> PersonalOf(Guid userId) =>
        database.AccessTokens.Where(
            t => t.UserId == userId && t.Kind == AccessTokenKind.Personal && t.RevokedAt == null);

    private async Task<CreatedAccessToken> CreateAsync(
        Guid userId,
        AccessTokenKind kind,
        string? name,
        Guid? runId,
        IReadOnlyCollection<string> scopes,
        TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        if (scopes.Count == 0 || scopes.Any(scope => !AccessTokenScopes.All.Contains(scope)))
        {
            throw new ArgumentException("A token needs at least one scope, and only known scopes.", nameof(scopes));
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "A token's lifetime must be positive.");
        }

        // 256 random bits.
        var prefix = kind == AccessTokenKind.Delegated ? DelegatedPrefix : PersonalPrefix;
        var token = prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

        var now = clock.GetUtcNow();
        var entity = new AccessToken
        {
            Id = Guid.CreateVersion7(now),
            UserId = userId,
            Kind = kind,
            Name = name,
            Hash = Hash(token),
            Scopes = [.. scopes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            RunId = runId,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };

        database.AccessTokens.Add(entity);
        await database.SaveChangesAsync(cancellationToken);

        return new CreatedAccessToken(entity.Id, token, entity.ExpiresAt);
    }
}
