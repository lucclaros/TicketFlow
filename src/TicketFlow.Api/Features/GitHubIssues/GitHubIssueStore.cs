using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.GitHubIssues;

/// <summary>What happens to the issue of a ticket in the database. The caller saves.</summary>
internal static class GitHubIssueStore
{
    /// <summary>Whether a run may propose an issue for the ticket: it is not closed, and has none.</summary>
    public static async Task<bool> CanProposeAsync(
        AppDbContext database, GitHubOptions options, Guid ticketId, CancellationToken cancellationToken) =>
        options.Mode != GitHubMode.Off
        && await database.Tickets.AnyAsync(t => t.Id == ticketId && t.Status != TicketStatus.Closed, cancellationToken)
        && !await database.GitHubIssues.AnyAsync(
            i => i.TicketId == ticketId
                && (i.Status == GitHubIssueStatus.Queued || i.Status == GitHubIssueStatus.Created),
            cancellationToken);

    /// <summary>
    /// Carries out an approved proposal: it stores what will be sent. The caller has locked the ticket, so two
    /// approvals never store two.
    /// </summary>
    public static async Task ApproveAsync(
        AppDbContext database,
        GitHubOptions options,
        Ticket ticket,
        ActionProposal proposal,
        Actor approver,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ticket.EnsureReportable(approver);

        // The approver read where it goes, so it goes there or nowhere.
        var values = proposal.ReadPayload();
        var demo = values.Demo == true;
        if (options.Mode != (demo ? GitHubMode.Demo : GitHubMode.Live) || !options.IsRepository(values.Repository))
        {
            throw new TicketRuleException(
                TicketRuleError.InvalidState,
                "The GitHub configuration changed after the agent proposed it. Ask the agent again.");
        }

        var marker = values.MarkerId!.Value;
        var issue = await database.GitHubIssues.FindAsync([ticket.Id], cancellationToken);
        if (issue is { CanBeReplaced: false })
        {
            throw new TicketRuleException(TicketRuleError.InvalidState, "This ticket already has a GitHub issue.");
        }

        if (issue is { MayExist: true } && issue.MarkerId != marker)
        {
            // Proposed before the first one failed. The look-up would not find that one, and there would be two.
            throw new TicketRuleException(
                TicketRuleError.InvalidState,
                "An earlier issue of this ticket may be on GitHub, and this proposal does not know. Ask the agent again.");
        }

        if (issue is null)
        {
            issue = new GitHubIssue
            {
                TicketId = ticket.Id,
                Repository = "",
                Title = "",
                Body = "",
            };
            database.GitHubIssues.Add(issue);
        }

        if (!issue.MayExist)
        {
            issue.CreatedAt = now;
        }

        issue.ProposalId = proposal.Id;
        issue.MarkerId = marker;
        issue.Repository = values.Repository!;
        issue.Title = values.Title!;
        issue.Body = values.Body!;
        issue.Status = demo ? GitHubIssueStatus.Demo : GitHubIssueStatus.Queued;
        issue.NextAttemptAt = demo ? null : now;
        issue.Attempts = 0;
        issue.ErrorCode = null;
    }

    /// <summary>
    /// Follows the issue on GitHub. When it closes, support staff get an internal note, in our words: nothing that
    /// somebody wrote on GitHub is copied. An older state than the known one changes nothing.
    /// </summary>
    public static void Follow(AppDbContext database, GitHubIssue issue, GitHubIssueState state, DateTimeOffset now)
    {
        if (state.UpdatedAt is not { } at || at < issue.StateAt || state.State is not ("open" or "closed"))
        {
            return;
        }

        issue.StateAt = at.ToUniversalTime();
        if (issue.IsClosed == state.IsClosed)
        {
            return;
        }

        issue.IsClosed = state.IsClosed;
        if (state.IsClosed)
        {
            var reason = state.StateReason switch
            {
                "completed" => " as completed",
                "not_planned" => " as not planned",
                "duplicate" => " as a duplicate",
                _ => "",
            };
            database.TicketInternalNotes.Add(TicketInternalNote.FromGitHub(
                issue.TicketId, $"GitHub issue #{issue.Number} of {issue.Repository} was closed{reason}.", now));
        }
    }
}
