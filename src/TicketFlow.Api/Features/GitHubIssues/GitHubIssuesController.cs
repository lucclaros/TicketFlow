using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.GitHubIssues;

/// <summary>
/// The issue of a ticket, or the request that demo mode kept. <c>Number</c> and <c>Url</c> are only there for one that
/// is on GitHub.
/// </summary>
public sealed record GitHubIssueResponse(
    [property: JsonConverter(typeof(EnumNameConverter<GitHubIssueStatus>))] GitHubIssueStatus Status,
    string Repository,
    string Title,
    string Body,
    string Label,
    string? ApprovedByName,
    DateTimeOffset? ApprovedAt,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    string? ErrorCode,
    string? Error,
    int? Number,
    string? Url,
    bool IsClosed);

/// <summary><c>Issue</c> is null when nobody approved one.</summary>
public sealed record TicketGitHubIssueResponse(GitHubIssueResponse? Issue);

/// <summary>The GitHub issue of a ticket, for support staff (AD-13). No access token reaches it.</summary>
[ApiController]
[Route("api/tickets/{id:guid}/github-issue")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GitHubIssuesController(AppDbContext database) : ControllerBase
{
    /// <summary>The ticket's issue, as far as TicketFlow knows.</summary>
    [HttpGet]
    [ProducesResponseType<TicketGitHubIssueResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketGitHubIssueResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        if (!await database.Tickets.VisibleTo(User).AnyAsync(t => t.Id == id, cancellationToken))
        {
            return this.TicketNotFound();
        }

        var found = await database.GitHubIssues
            .AsNoTracking()
            .Where(i => i.TicketId == id)
            .Join(database.ActionProposals, i => i.ProposalId, p => p.Id, (i, p) => new
            {
                Issue = i,
                p.DecidedAt,
                ApprovedBy = database.Users.Where(u => u.Id == p.DecidedById).Select(u => u.DisplayName).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is not { Issue: var issue })
        {
            return new TicketGitHubIssueResponse(null);
        }

        return new TicketGitHubIssueResponse(new GitHubIssueResponse(
            issue.Status,
            issue.Repository,
            issue.Title,
            issue.Body,
            GitHubOptions.Label,
            found.ApprovedBy,
            found.DecidedAt,
            issue.Attempts,
            issue.NextAttemptAt,
            issue.ErrorCode,
            issue.ErrorCode is { } code ? GitHubErrors.Describe(code) : null,
            issue.Number,
            // Made here and not taken from an answer, so it can only lead to GitHub.
            issue.Number is { } number ? $"https://github.com/{issue.Repository}/issues/{number}" : null,
            issue.IsClosed));
    }
}
