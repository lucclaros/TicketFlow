using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AiRuns;

namespace TicketFlow.Api.Features.AccessTokens;

public enum AccessTokenKind
{
    /// <summary>Created for one AI run, which acts as the user who started it (AD-02).</summary>
    Delegated = 1,

    /// <summary>Created by a user for a client of their own, such as an MCP client.</summary>
    Personal = 2,
}

/// <summary>
/// A bearer credential for the read endpoints that accept one. Only the SHA-256 hash of the token is
/// stored: the token itself is shown once, when it is created, and never again.
/// </summary>
public sealed class AccessToken
{
    public const int NameMaxLength = 100;

    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public AccessTokenKind Kind { get; init; }

    /// <summary>The label a user gives a personal token. Delegated tokens have none.</summary>
    public string? Name { get; init; }

    /// <summary>SHA-256 of the token.</summary>
    public required byte[] Hash { get; init; }

    public required string[] Scopes { get; init; }

    /// <summary>The run a delegated token belongs to.</summary>
    public Guid? RunId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? RevokedAt { get; set; }
}

internal sealed class AccessTokenConfiguration : IEntityTypeConfiguration<AccessToken>
{
    public void Configure(EntityTypeBuilder<AccessToken> builder)
    {
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Name).HasMaxLength(AccessToken.NameMaxLength);

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AiRun>().WithMany().HasForeignKey(t => t.RunId).OnDelete(DeleteBehavior.Cascade);

        // Authentication looks tokens up by hash; revocation looks them up by run.
        builder.HasIndex(t => t.Hash).IsUnique();
        builder.HasIndex(t => t.UserId);
        builder.HasIndex(t => t.RunId);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_AccessTokens_Kind", "\"Kind\" IN (1, 2)");
            t.HasCheckConstraint("CK_AccessTokens_Hash", "octet_length(\"Hash\") = 32");
            t.HasCheckConstraint("CK_AccessTokens_Scopes", "cardinality(\"Scopes\") > 0");
            t.HasCheckConstraint("CK_AccessTokens_ExpiresAt", "\"ExpiresAt\" > \"CreatedAt\"");

            // A delegated token belongs to a run and has no name; a personal token has a name and no run.
            // The name is tested for NULL first: a check whose result is NULL passes (R-004-1).
            t.HasCheckConstraint(
                "CK_AccessTokens_KindFields",
                "(\"Kind\" = 1 AND \"RunId\" IS NOT NULL AND \"Name\" IS NULL) OR "
                + "(\"Kind\" = 2 AND \"RunId\" IS NULL AND \"Name\" IS NOT NULL AND btrim(\"Name\") <> '')");
        });
    }
}
