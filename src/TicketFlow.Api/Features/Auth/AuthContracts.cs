using System.ComponentModel.DataAnnotations;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.Auth;

// There is deliberately no role property: public registration always creates a Requester.
public sealed record RegisterRequest(
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required, StringLength(ApplicationUser.DisplayNameMaxLength)] string DisplayName,
    [Required, StringLength(PasswordRules.MaximumLength, MinimumLength = PasswordRules.MinimumLength)] string Password);

public sealed record LoginRequest(
    [Required, StringLength(256)] string Email,
    [Required, StringLength(PasswordRules.MaximumLength)] string Password);

public sealed record SessionResponse(Guid Id, string Email, string DisplayName, string Role);

public sealed record AntiforgeryResponse(string Token);

public static class PasswordRules
{
    public const int MinimumLength = 10;
    public const int MaximumLength = 128;
}
