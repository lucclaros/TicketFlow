using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;

namespace TicketFlow.Api.Features.Categories;

public sealed record CategoryResponse(int Id, string Name);

[ApiController]
[Route("api/categories")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CategoriesController(AppDbContext database) : ControllerBase
{
    /// <summary>Returns the categories that can be chosen for a new ticket, by name.</summary>
    [HttpGet]
    [AccessTokenScope(AccessTokenScopes.TicketsRead)]
    [ProducesResponseType<CategoryResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<CategoryResponse[]> List(CancellationToken cancellationToken) =>
        await database.Categories
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .Select(c => new CategoryResponse(c.Id, c.Name))
            .ToArrayAsync(cancellationToken);
}
