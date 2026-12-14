using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TicketFlow.Api.Data;
using TicketFlow.Api.Infrastructure;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Auth;

[ApiController]
[Route("api/auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuthController(
    AccountService accounts,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    IAntiforgery antiforgery) : ControllerBase
{
    /// <summary>Issues the token that every write request sends in the X-XSRF-TOKEN header.</summary>
    [HttpGet("antiforgery")]
    [ProducesResponseType<AntiforgeryResponse>(StatusCodes.Status200OK)]
    public ActionResult<AntiforgeryResponse> Antiforgery() =>
        new AntiforgeryResponse(antiforgery.GetAndStoreTokens(HttpContext).RequestToken!);

    /// <summary>Creates a Requester account. It does not sign the user in.</summary>
    [HttpPost("register")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        var result = await accounts.CreateAsync(
            request.Email, request.DisplayName, request.Password, Roles.Requester, cancellationToken);

        if (result.Succeeded)
        {
            return StatusCode(StatusCodes.Status201Created);
        }

        if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
        {
            return Problem(
                title: "An account with this email already exists.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = "email_taken" });
        }

        foreach (var error in result.Errors)
        {
            var field = error.Code.StartsWith("Password", StringComparison.Ordinal)
                ? nameof(RegisterRequest.Password)
                : nameof(RegisterRequest.Email);
            ModelState.AddModelError(field, error.Description);
        }

        return ValidationProblem(ModelState);
    }

    [HttpPost("login")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    [ProducesResponseType<SessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<SessionResponse>> Login(LoginRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());

        if (user is not null)
        {
            var result = await signIn.PasswordSignInAsync(
                user, request.Password, isPersistent: false, lockoutOnFailure: true);

            if (result.Succeeded)
            {
                return await ToSessionAsync(user);
            }
        }

        // One message for unknown email, wrong password and lockout, so accounts cannot be probed here.
        return Problem(
            title: "Invalid email or password, or the account is temporarily locked.",
            statusCode: StatusCodes.Status401Unauthorized,
            extensions: new Dictionary<string, object?> { ["code"] = "invalid_credentials" });
    }

    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return NoContent();
    }

    /// <summary>Returns the signed-in user.</summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType<SessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SessionResponse>> Me()
    {
        var user = await users.FindByIdAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        return user is null ? Unauthorized() : await ToSessionAsync(user);
    }

    private async Task<SessionResponse> ToSessionAsync(ApplicationUser user) =>
        new(user.Id, user.Email!, user.DisplayName, (await users.GetRolesAsync(user)).Single());
}
