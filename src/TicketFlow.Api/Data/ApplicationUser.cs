using Microsoft.AspNetCore.Identity;

namespace TicketFlow.Api.Data;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public const int DisplayNameMaxLength = 100;

    public required string DisplayName { get; set; }
}
