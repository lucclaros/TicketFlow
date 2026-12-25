using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.GitHubIssues;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// Checks the actions that a run proposes before they are stored (AD-07). The AI service's tools already limit
/// them, and the API does not rely on it: a proposal for another ticket, or with a value that is not valid, is
/// left out.
/// </summary>
internal static class ProposalIntake
{
    public const int MaxProposals = 10;
    public const int ReasonMaxLength = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Returns the valid proposals, in order.</summary>
    public static async Task<IReadOnlyList<CheckedProposal>> CheckAsync(
        AppDbContext database,
        GitHubOptions github,
        Guid ticketId,
        AiServiceProposal?[] proposals,
        CancellationToken cancellationToken)
    {
        List<CheckedProposal> valid = [];
        foreach (var proposal in proposals)
        {
            var rationale = TicketText.Normalize(proposal?.Rationale);
            if (proposal is null
                || proposal.TicketId != ticketId
                || !TicketText.IsValid(rationale, ActionProposal.RationaleMaxLength)
                || Read(proposal.Payload) is not { } values
                || await CheckAsync(
                    database, github, ticketId, proposal.Kind, values, cancellationToken) is not { } accepted)
            {
                continue;
            }

            valid.Add(accepted with { Rationale = rationale });
        }

        return valid;
    }

    private static async Task<CheckedProposal?> CheckAsync(
        AppDbContext database,
        GitHubOptions github,
        Guid ticketId,
        string? kind,
        Values values,
        CancellationToken cancellationToken)
    {
        switch (kind)
        {
            case "classify" when values is { Category: { } name, Priority: { } priority }
                && values with { Category = null, Priority = null } == Values.None
                && Named<TicketPriority>(priority) is { } level:
                var category = await database.Categories
                    .Where(c => c.IsActive && c.Name == name)
                    .Select(c => new { c.Id, c.Name })
                    .SingleOrDefaultAsync(cancellationToken);
                return category is null ? null : new(
                    ActionProposalKind.Classify,
                    new() { CategoryId = category.Id, Category = category.Name, Priority = level });

            case "assign" when values is { AssigneeId: { } assigneeId }
                && values with { AssigneeId = null } == Values.None:
                var assignee = await database.UserRoles
                    .Where(link => link.UserId == assigneeId)
                    .Join(
                        database.Roles.Where(r => r.Name == Roles.SupportAgent || r.Name == Roles.Administrator),
                        link => link.RoleId, role => role.Id, (link, _) => link.UserId)
                    .Join(database.Users, id => id, user => user.Id, (_, user) => user.DisplayName)
                    .SingleOrDefaultAsync(cancellationToken);
                return assignee is null ? null : new(
                    ActionProposalKind.Assign, new() { AssigneeId = assigneeId, AssigneeName = assignee });

            case "status" when values is { Status: { } target }
                && values with { Status = null, Comment = null } == Values.None
                && Named<TicketStatus>(target) is { } status and not TicketStatus.Open:
                var comment = TicketText.Normalize(values.Comment);
                return comment.Length > 0 && !TicketText.IsValid(comment, TicketComment.BodyMaxLength) ? null : new(
                    ActionProposalKind.Status,
                    new() { Status = status, Comment = comment.Length > 0 ? comment : null });

            case "internal_note" when values with { Body = null } == Values.None:
                var body = TicketText.Normalize(values.Body);
                return TicketText.IsValid(body, TicketInternalNote.BodyMaxLength)
                    ? new(ActionProposalKind.InternalNote, new() { Body = body })
                    : null;

            case "escalate" when values with { Reason = null } == Values.None:
                var reason = TicketText.Normalize(values.Reason);
                return TicketText.IsValid(reason, ReasonMaxLength)
                    ? new(ActionProposalKind.Escalate, new() { Reason = reason })
                    : null;

            case "github_issue" when values with { Title = null, Body = null } == Values.None:
                return await IssueAsync(database, github, ticketId, values, cancellationToken);

            default:
                return null;
        }
    }

    /// <summary>The issue as it will be sent, without personal data or secrets, and where.</summary>
    private static async Task<CheckedProposal?> IssueAsync(
        AppDbContext database, GitHubOptions github, Guid ticketId, Values values, CancellationToken cancellationToken)
    {
        var title = TicketText.Normalize(values.Title);
        var body = TicketText.Normalize(values.Body);
        if (!TicketText.IsValid(title, GitHubIssueText.ModelTitleMaxLength)
            || !TicketText.IsValid(body, GitHubIssueText.ModelBodyMaxLength)
            || !await GitHubIssueStore.CanProposeAsync(database, github, ticketId, cancellationToken))
        {
            return null;
        }

        var ticket = await database.Tickets.AsNoTracking().SingleAsync(t => t.Id == ticketId, cancellationToken);
        var people = await TicketPeople.OfTextAsync(database, ticket, $"{title}\n{body}", cancellationToken);
        // One that may exist already is looked up by its own marker.
        var marker = await database.GitHubIssues
            .Where(i => i.TicketId == ticketId && i.MayExist)
            .Select(i => (Guid?)i.MarkerId)
            .SingleOrDefaultAsync(cancellationToken) ?? Guid.NewGuid();
        return GitHubIssueText.Compose(ticketId, ticket.Number, marker, title, body, people) is not { } text
            ? null
            : new(
                ActionProposalKind.GitHubIssue,
                new()
                {
                    Title = text.Title,
                    Body = text.Body,
                    Repository = github.Repository,
                    Label = GitHubOptions.Label,
                    Demo = github.Mode == GitHubMode.Demo,
                    MarkerId = marker,
                });
    }

    private static Values? Read(JsonElement? payload)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } value)
        {
            return null;
        }

        try
        {
            return value.Deserialize<Values>(Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // By its exact name: a number is not one.
    private static TEnum? Named<TEnum>(string name)
        where TEnum : struct, Enum =>
        Enum.GetNames<TEnum>().Contains(name) ? Enum.Parse<TEnum>(name) : null;

    /// <summary>The values as the AI service sends them.</summary>
    private sealed record Values(
        string? Category,
        string? Priority,
        Guid? AssigneeId,
        string? Status,
        string? Comment,
        string? Body,
        string? Reason,
        string? Title)
    {
        public static readonly Values None = new(null, null, null, null, null, null, null, null);
    }
}

internal sealed record CheckedProposal(ActionProposalKind Kind, ActionProposalPayload Payload)
{
    public string Rationale { get; init; } = "";
}
