using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using TicketFlow.Api.Features.Tickets;

namespace TicketFlow.Api.Infrastructure;

public static class RateLimitPolicies
{
    public const string Authentication = "authentication";
    public const string AiRuns = "ai-runs";
    public const string KnowledgeBaseSearch = "kb-search";

    public static IServiceCollection AddRateLimitPolicies(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (rejected, _) => await RefuseAsync(rejected);

            // Sign-in and registration attempts, per client address.
            options.AddPolicy(Authentication, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => PerMinute(context, "RateLimiting:AuthenticationPermitsPerMinute", 10)));

            // Started AI runs, per user: each one may cost a model call. The middleware runs after
            // authentication, so the user is known; the endpoint refuses anyone else afterwards.
            options.AddPolicy(AiRuns, context => RateLimitPartition.GetFixedWindowLimiter(
                UserOrAddress(context), _ => PerMinute(context, "RateLimiting:AiRunsPerMinute", 10)));

            // Each search embeds its question, and a token can ask for as many as it likes. The limit is of the user,
            // with a session and with all their tokens together.
            options.AddPolicy(KnowledgeBaseSearch, context => RateLimitPartition.GetFixedWindowLimiter(
                UserOrAddress(context), _ => PerMinute(context, "RateLimiting:KnowledgeBaseSearchesPerMinute", 60)));
        });

    /// <summary>The same answer for every policy: a code, and how long to wait when the limiter says it.</summary>
    private static Task RefuseAsync(OnRejectedContext rejected)
    {
        if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
        {
            var seconds = Math.Max(1, (long)Math.Ceiling(wait.TotalSeconds));
            rejected.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }

        return Results.Problem(
                title: "Too many requests. Wait before trying again.",
                statusCode: StatusCodes.Status429TooManyRequests,
                extensions: new Dictionary<string, object?> { ["code"] = "rate_limited" })
            .ExecuteAsync(rejected.HttpContext);
    }

    private static string UserOrAddress(HttpContext context) =>
        context.User.Identity?.IsAuthenticated == true
            ? $"user:{context.User.GetUserId()}"
            : $"address:{context.Connection.RemoteIpAddress}";

    private static FixedWindowRateLimiterOptions PerMinute(HttpContext context, string key, int defaultLimit) =>
        new()
        {
            PermitLimit = context.RequestServices.GetRequiredService<IConfiguration>().GetValue(key, defaultLimit),
            Window = TimeSpan.FromMinutes(1),
        };
}
