using Microsoft.AspNetCore.Mvc;

namespace TicketFlow.Api.Features.Tickets;

internal static class TicketProblems
{
    // Same answer for "does not exist" and "not yours", so ids cannot be probed.
    public static ObjectResult TicketNotFound(this ControllerBase controller) =>
        controller.Coded(StatusCodes.Status404NotFound, "ticket_not_found", "Ticket not found.");

    public static ObjectResult VersionConflict(this ControllerBase controller) => controller.Coded(
        StatusCodes.Status409Conflict, "version_conflict", "The ticket changed since you read it.");

    public static ObjectResult Coded(this ControllerBase controller, int status, string code, string title) =>
        controller.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
