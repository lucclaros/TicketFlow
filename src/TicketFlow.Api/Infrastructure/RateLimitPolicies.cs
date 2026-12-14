using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace TicketFlow.Api.Infrastructure;

public static class RateLimitPolicies
{
    public const string Authentication = "authentication";

    /// <summary>Limits sign-in and registration attempts per client address.</summary>
    public static IServiceCollection AddAuthenticationRateLimit(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Authentication, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = context.RequestServices.GetRequiredService<IConfiguration>()
                        .GetValue("RateLimiting:AuthenticationPermitsPerMinute", 10),
                    Window = TimeSpan.FromMinutes(1),
                }));
        });
}
