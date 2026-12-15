using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Agents;

public sealed record AgentResponse(Guid Id, string DisplayName);

[ApiController]
[Route("api/agents")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AgentsController(AppDbContext database) : ControllerBase
{
    /// <summary>Returns who a ticket can be assigned to: support agents and administrators.</summary>
    [HttpGet]
    [ProducesResponseType<AgentResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<AgentResponse[]> List(CancellationToken cancellationToken)
    {
        var staffRoles = database.Roles
            .Where(r => r.Name == Domain.Roles.SupportAgent || r.Name == Domain.Roles.Administrator)
            .Select(r => r.Id);

        return await database.Users
            .Where(u => database.UserRoles.Any(link => link.UserId == u.Id && staffRoles.Contains(link.RoleId)))
            .OrderBy(u => u.DisplayName)
            .ThenBy(u => u.Id)
            .Select(u => new AgentResponse(u.Id, u.DisplayName))
            .ToArrayAsync(cancellationToken);
    }
}
