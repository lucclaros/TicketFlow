using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>Builds the representation of proposals. The caller must have checked that the run is visible.</summary>
internal static class ProposalReader
{
    public static async Task<ActionProposalResponse[]> OfRunAsync(
        AppDbContext database, Guid runId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await ReadAsync(database, database.ActionProposals.Where(p => p.RunId == runId), now, cancellationToken);

    public static async Task<ActionProposalResponse> FindAsync(
        AppDbContext database, Guid id, DateTimeOffset now, CancellationToken cancellationToken) =>
        (await ReadAsync(database, database.ActionProposals.Where(p => p.Id == id), now, cancellationToken)).Single();

    /// <summary>What approving a proposal would find, so nobody has to try to know.</summary>
    public static ActionProposalStatus StatusNow(
        ActionProposalStatus stored, DateTimeOffset expiresAt, uint ticketVersion, long? readVersion, DateTimeOffset now) =>
        stored != ActionProposalStatus.Pending ? stored
            : expiresAt <= now ? ActionProposalStatus.Expired
            : ticketVersion != readVersion ? ActionProposalStatus.Stale
            : ActionProposalStatus.Pending;

    private static async Task<ActionProposalResponse[]> ReadAsync(
        AppDbContext database,
        IQueryable<ActionProposal> proposals,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var found = await proposals
            .AsNoTracking()
            .OrderBy(p => p.Ordinal)
            .Select(p => new
            {
                Proposal = p,
                ReadVersion = database.AiRuns.Where(r => r.Id == p.RunId).Select(r => r.TicketVersion).First(),
                TicketVersion = database.AiRuns.Where(r => r.Id == p.RunId)
                    .Join(database.Tickets, r => r.TicketId, t => t.Id, (_, t) => t.Version).First(),
                DecidedByName = database.Users.Where(u => u.Id == p.DecidedById).Select(u => u.DisplayName)
                    .FirstOrDefault(),
            })
            .ToArrayAsync(cancellationToken);

        return
        [
            .. found.Select(f => new ActionProposalResponse(
                f.Proposal.Id,
                f.Proposal.Kind,
                f.Proposal.ReadPayload(),
                f.Proposal.Rationale,
                StatusNow(f.Proposal.Status, f.Proposal.ExpiresAt, f.TicketVersion, f.ReadVersion, now),
                f.Proposal.CreatedAt,
                f.Proposal.ExpiresAt,
                f.DecidedByName,
                f.Proposal.DecidedAt)),
        ];
    }
}
