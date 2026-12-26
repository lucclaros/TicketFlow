using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.GitHubIssues;
using TicketFlow.Api.Features.Notifications;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// Decides on what a run proposed (AD-07). Approving runs the ordinary operation as the approver, with their
/// permissions and not the run's. No access token reaches these endpoints: a person decides.
/// </summary>
[ApiController]
[Route("api/ai/proposals/{id:guid}")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProposalsController(
    AppDbContext database,
    TicketReader reader,
    IOptions<GitHubOptions> github,
    GitHubIssueQueue gitHubIssues,
    IOptions<NotificationOptions> notificationOptions,
    NotificationQueue notifications,
    TimeProvider clock)
    : ControllerBase
{
    /// <summary>
    /// Executes a pending proposal. The change, its history, the run's version and the proposal's status are
    /// saved together, or none of them is.
    /// </summary>
    [HttpPost("approve")]
    [ProducesResponseType<ProposalApprovedResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProposalApprovedResponse>> Approve(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var (found, refusal) = await FindPendingAsync(id, cancellationToken);
        if (found is not { } pending)
        {
            await transaction.CommitAsync(cancellationToken);
            return refusal!;
        }

        var (proposal, run, approver) = pending;
        var ticketId = run.TicketId!.Value;

        // Anyone else changing the ticket waits for this, and then finds that it changed. No update of the key,
        // so that new comments and runs, which only refer to the ticket, do not wait.
        await database.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "Tickets" WHERE "Id" = {ticketId} FOR NO KEY UPDATE""", cancellationToken);
        var ticket = await database.Tickets
            .Include(t => t.Category)
            .SingleAsync(t => t.Id == ticketId, cancellationToken);

        if (ticket.Version != run.TicketVersion)
        {
            proposal.Status = ActionProposalStatus.Stale;
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Conflicted("proposal_stale", "The ticket changed after the AI read it. Nothing was done.");
        }

        var now = clock.GetUtcNow();
        try
        {
            await ExecuteAsync(ticket, proposal, approver, now, cancellationToken);
        }
        catch (TicketRuleException refused)
        {
            // The transaction is rolled back. The proposal stays pending: someone else may be allowed, or
            // another proposal of the run may have to go first.
            return refused.Error == TicketRuleError.NotAllowed
                ? this.Coded(StatusCodes.Status403Forbidden, "action_not_allowed", refused.Message)
                : Conflicted("proposal_not_possible", refused.Message);
        }

        proposal.Status = ActionProposalStatus.Executed;
        proposal.DecidedById = approver.Id;
        proposal.DecidedAt = now;
        var read = run.TicketVersion;
        await database.SaveChangesAsync(cancellationToken);

        // The run's other proposals go on from here: only a change by someone else makes them stale.
        long current = ticket.Version;
        var advanced = await database.AiRuns
            .Where(r => r.Id == run.Id && r.TicketVersion == read)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.TicketVersion, current), cancellationToken);
        if (advanced != 1)
        {
            throw new InvalidOperationException($"The version of AI run {run.Id} changed while it was locked.");
        }

        await transaction.CommitAsync(cancellationToken);
        if (proposal.Kind == ActionProposalKind.GitHubIssue)
        {
            gitHubIssues.Notify();
        }
        else if (proposal.Kind == ActionProposalKind.Escalate)
        {
            notifications.Notify();
        }

        return new ProposalApprovedResponse(
            await ProposalReader.FindAsync(database, id, clock.GetUtcNow(), cancellationToken),
            (await reader.FindAsync(ticketId, User, cancellationToken))!);
    }

    /// <summary>Rejects a pending proposal. It is kept, with who rejected it.</summary>
    [HttpPost("reject")]
    [ProducesResponseType<ActionProposalResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ActionProposalResponse>> Reject(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var (found, refusal) = await FindPendingAsync(id, cancellationToken);
        if (found is { } pending)
        {
            pending.Proposal.Status = ActionProposalStatus.Rejected;
            pending.Proposal.DecidedById = pending.Actor.Id;
            pending.Proposal.DecidedAt = clock.GetUtcNow();
            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return refusal ?? (ActionResult<ActionProposalResponse>)await ProposalReader.FindAsync(
            database, id, clock.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// The proposal, if it can still be decided. It locks the run first, so the decisions on a run's proposals
    /// happen one after the other, and each one sees what the one before it left.
    /// </summary>
    private async Task<(PendingProposal? Found, ActionResult? Refusal)> FindPendingAsync(
        Guid id, CancellationToken cancellationToken)
    {
        // The role as it is now: the session's may be some minutes old.
        var userId = User.GetUserId();
        var actor = new Actor(userId, await RoleOfAsync(userId, cancellationToken));
        if (!actor.IsSupportStaff)
        {
            return (null, this.Coded(
                StatusCodes.Status403Forbidden, "action_not_allowed", "Only support staff can decide on a proposal."));
        }

        var visibleTickets = database.Tickets.VisibleTo(User).Select(t => t.Id);
        var runId = await database.ActionProposals
            .Where(p => p.Id == id)
            .Join(database.AiRuns, p => p.RunId, r => r.Id, (_, r) => r)
            .Where(r => visibleTickets.Contains(r.TicketId!.Value))
            .Select(r => (Guid?)r.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (runId is null)
        {
            return (null, this.Coded(StatusCodes.Status404NotFound, "proposal_not_found", "Proposal not found."));
        }

        await database.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "AiRuns" WHERE "Id" = {runId} FOR NO KEY UPDATE""", cancellationToken);
        var run = await database.AiRuns.AsNoTracking().SingleAsync(r => r.Id == runId, cancellationToken);
        var proposal = await database.ActionProposals.SingleAsync(p => p.Id == id, cancellationToken);

        if (proposal.Status == ActionProposalStatus.Pending && proposal.ExpiresAt <= clock.GetUtcNow())
        {
            proposal.Status = ActionProposalStatus.Expired;
            await database.SaveChangesAsync(cancellationToken);
        }

        return proposal.Status switch
        {
            ActionProposalStatus.Pending => (new PendingProposal(proposal, run, actor), null),
            ActionProposalStatus.Stale => (null, Conflicted(
                "proposal_stale", "The ticket changed after the AI read it. Nothing was done.")),
            ActionProposalStatus.Expired => (null, Conflicted(
                "proposal_expired", "Nobody decided on this proposal in time.")),
            _ => (null, Conflicted("proposal_decided", "Someone already decided on this proposal.")),
        };
    }

    private async Task ExecuteAsync(
        Ticket ticket, ActionProposal proposal, Actor approver, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var values = proposal.ReadPayload();
        switch (proposal.Kind)
        {
            case ActionProposalKind.Classify:
                var category = await database.Categories.FindAsync([values.CategoryId!.Value], cancellationToken)
                    ?? throw new TicketRuleException(TicketRuleError.InvalidCategory, "Choose an available category.");
                Record(ticket.Classify(approver, category, values.Priority!.Value, now));
                break;

            case ActionProposalKind.Assign:
                var assigneeId = values.AssigneeId!.Value;
                var assignee = new Actor(assigneeId, await RoleOfAsync(assigneeId, cancellationToken));
                Record([ticket.Assign(approver, assignee, now)]);
                break;

            case ActionProposalKind.Status:
                var assigneeIsSupportStaff = ticket.AssigneeId is { } current
                    && new Actor(current, await RoleOfAsync(current, cancellationToken)).IsSupportStaff;
                var change = ticket.ChangeStatus(
                    approver, values.Status!.Value, values.Comment, assigneeIsSupportStaff, now);
                if (change.Comment is not null)
                {
                    database.TicketComments.Add(change.Comment);
                }

                Record(change.History);
                break;

            case ActionProposalKind.InternalNote:
                database.TicketInternalNotes.Add(
                    TicketInternalNote.Write(ticket.Id, approver, values.Body!, now).SuggestedBy(proposal.RunId));
                break;

            case ActionProposalKind.Escalate:
                Record(ticket.Classify(approver, ticket.Category, TicketPriority.Urgent, now));
                database.TicketInternalNotes.Add(
                    TicketInternalNote.Write(ticket.Id, approver, $"Escalated: {values.Reason}", now)
                        .SuggestedBy(proposal.RunId));
                if (notificationOptions.Value.Mode != NotificationMode.Off)
                {
                    // Only stored here: the channel is never called while the ticket is locked.
                    database.EscalationNotifications.Add(
                        EscalationNotification.For(proposal, ticket, notificationOptions.Value, now));
                }

                break;

            case ActionProposalKind.GitHubIssue:
                // Only stored here: GitHub is never called while the ticket is locked.
                await GitHubIssueStore.ApproveAsync(
                    database, github.Value, ticket, proposal, approver, now, cancellationToken);
                break;

            default:
                throw new InvalidOperationException($"Unknown proposal kind {proposal.Kind}.");
        }

        void Record(IEnumerable<TicketHistoryEntry> entries)
        {
            foreach (var entry in entries)
            {
                entry.SuggestedBy(proposal.RunId);
                database.TicketHistory.Add(entry);
            }
        }
    }

    private ObjectResult Conflicted(string code, string title) =>
        this.Coded(StatusCodes.Status409Conflict, code, title);

    // Empty for an unknown user, who can do nothing.
    private async Task<string> RoleOfAsync(Guid userId, CancellationToken cancellationToken) =>
        await database.UserRoles
            .Where(link => link.UserId == userId)
            .Join(database.Roles, link => link.RoleId, role => role.Id, (_, role) => role.Name!)
            .SingleOrDefaultAsync(cancellationToken) ?? string.Empty;

    private sealed record PendingProposal(ActionProposal Proposal, AiRun Run, Actor Actor);
}
