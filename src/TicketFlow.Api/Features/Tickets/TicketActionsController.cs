using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

/// <summary>
/// Changes to an existing ticket. Each request carries the version the user read: a change made by
/// someone else since then, or while this one is being saved, is answered with 409.
/// </summary>
[ApiController]
[Route("api/tickets/{id:guid}")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TicketActionsController(AppDbContext database, TicketReader reader, TimeProvider clock)
    : ControllerBase
{
    private const string Staff = Roles.SupportAgent + "," + Roles.Administrator;

    /// <summary>Takes, reassigns or unassigns a ticket.</summary>
    [HttpPut("assignee")]
    [Authorize(Roles = Staff)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TicketResponse>> Assign(
        Guid id, AssignTicketRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Version!.Value, cancellationToken, async ticket =>
        {
            Actor? assignee = request.AssigneeId is { } assigneeId
                ? new Actor(assigneeId, await RoleOfAsync(assigneeId, cancellationToken))
                : null;

            database.TicketHistory.Add(ticket.Assign(User.ToActor(), assignee, clock.GetUtcNow()));
        });

    /// <summary>Changes the category and priority.</summary>
    [HttpPut("classification")]
    [Authorize(Roles = Staff)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TicketResponse>> Classify(
        Guid id, ClassifyTicketRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Version!.Value, cancellationToken, async ticket =>
        {
            var category = await database.Categories.FindAsync([request.CategoryId!.Value], cancellationToken)
                ?? throw new TicketRuleException(TicketRuleError.InvalidCategory, "Choose an available category.");

            database.TicketHistory.AddRange(
                ticket.Classify(User.ToActor(), category, request.Priority!.Value, clock.GetUtcNow()));
        });

    /// <summary>
    /// Moves the ticket to another status. Requesters use it to reopen or close their resolved tickets.
    /// </summary>
    [HttpPost("status")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TicketResponse>> ChangeStatus(
        Guid id, ChangeStatusRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Version!.Value, cancellationToken, async ticket =>
        {
            var assigneeIsSupportStaff = ticket.AssigneeId is { } assigneeId
                && new Actor(assigneeId, await RoleOfAsync(assigneeId, cancellationToken)).IsSupportStaff;

            var change = ticket.ChangeStatus(
                User.ToActor(), request.Status!.Value, request.Comment, assigneeIsSupportStaff, clock.GetUtcNow());

            if (change.Comment is not null)
            {
                database.TicketComments.Add(change.Comment);
            }

            database.TicketHistory.AddRange(change.History);
        });

    /// <summary>
    /// Adds a comment. When the requester answers a ticket that waits for them, it goes back to
    /// InProgress in the same transaction.
    /// </summary>
    [HttpPost("comments")]
    [ProducesResponseType<CommentCreatedResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommentCreatedResponse>> Comment(
        Guid id, CreateCommentRequest request, CancellationToken cancellationToken)
    {
        var commentId = Guid.Empty;
        var result = await ChangeAsync(id, request.Version!.Value, cancellationToken, ticket =>
        {
            var (comment, reactivation) = ticket.AddComment(User.ToActor(), request.Body!, clock.GetUtcNow());
            commentId = comment.Id;

            // The ticket row is always written, so that xmin catches a concurrent change. EF would
            // skip the update when the new timestamp equals the previous one.
            database.Entry(ticket).Property(t => t.UpdatedAt).IsModified = true;
            database.TicketComments.Add(comment);

            if (reactivation is not null)
            {
                database.TicketHistory.Add(reactivation);
            }

            return Task.CompletedTask;
        });

        if (result.Value is not { } updated)
        {
            return result.Result!;
        }

        var saved = (await reader.CommentsAsync(id, cancellationToken)).Single(c => c.Id == commentId);
        return StatusCode(StatusCodes.Status201Created, new CommentCreatedResponse(saved, updated));
    }

    /// <summary>Loads the ticket, applies a change and saves it with its history in one transaction.</summary>
    private async Task<ActionResult<TicketResponse>> ChangeAsync(
        Guid id, uint version, CancellationToken cancellationToken, Func<Ticket, Task> change)
    {
        var ticket = await database.Tickets
            .VisibleTo(User)
            .Include(t => t.Category)
            .SingleOrDefaultAsync(t => t.Id == id, cancellationToken);

        if (ticket is null)
        {
            return this.TicketNotFound();
        }

        // Checked first: on a stale screen, "it changed" explains more than whatever rule fails next.
        if (ticket.Version != version)
        {
            return this.VersionConflict();
        }

        try
        {
            await change(ticket);

            // The update only applies if the row still has the version loaded above.
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (TicketRuleException refused)
        {
            return Refusal(refused);
        }
        catch (DbUpdateConcurrencyException)
        {
            return this.VersionConflict();
        }

        return (await reader.FindAsync(id, User, cancellationToken))!;
    }

    private ActionResult Refusal(TicketRuleException refused)
    {
        switch (refused.Error)
        {
            case TicketRuleError.NotAllowed:
                return this.Coded(StatusCodes.Status403Forbidden, "action_not_allowed", refused.Message);
            case TicketRuleError.InvalidState:
                return this.Coded(StatusCodes.Status409Conflict, "invalid_state", refused.Message);
            case TicketRuleError.AssigneeRequired:
                return this.Coded(StatusCodes.Status409Conflict, "assignee_required", refused.Message);
            default:
                var field = refused.Error switch
                {
                    TicketRuleError.InvalidAssignee => nameof(AssignTicketRequest.AssigneeId),
                    TicketRuleError.InvalidCategory => nameof(ClassifyTicketRequest.CategoryId),
                    _ => nameof(ChangeStatusRequest.Comment),
                };
                ModelState.AddModelError(field, refused.Message);
                return ValidationProblem(ModelState);
        }
    }

    // Empty for an unknown user, which is not a valid assignee either.
    private async Task<string> RoleOfAsync(Guid userId, CancellationToken cancellationToken) =>
        await database.UserRoles
            .Where(link => link.UserId == userId)
            .Join(database.Roles, link => link.RoleId, role => role.Id, (_, role) => role.Name!)
            .SingleOrDefaultAsync(cancellationToken) ?? string.Empty;
}
