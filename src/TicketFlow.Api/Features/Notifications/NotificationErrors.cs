namespace TicketFlow.Api.Features.Notifications;

/// <summary>Why a notification was not sent. What the channel answered is never stored or shown.</summary>
public static class NotificationErrors
{
    public const string Unavailable = "notification_unavailable";
    public const string RateLimited = "notification_rate_limited";
    public const string Refused = "notification_refused";
    public const string Expired = "notification_expired";
    public const string Off = "notification_off";

    public static string Describe(string code) => code switch
    {
        Unavailable => "The channel did not answer, or answered with an error.",
        RateLimited => "The channel asked to wait before the next message.",
        Refused => "The channel refused the message. An administrator has to check the webhook.",
        Expired => "It waited for too long, so it is no longer sent.",
        Off => "Notifications are not being sent now.",
        _ => "The notification could not be sent.",
    };
}

/// <summary>A message that the channel did not confirm.</summary>
public sealed class NotificationException(
    string code, bool canRetry, bool mayHaveArrived, string detail, DateTimeOffset? retryAt = null) : Exception(detail)
{
    /// <summary>One of <see cref="NotificationErrors"/>.</summary>
    public string Code { get; } = code;

    public bool CanRetry { get; } = canRetry;

    /// <summary>Whether the message may be in the channel anyway.</summary>
    public bool MayHaveArrived { get; } = mayHaveArrived;

    /// <summary>Not before this, when the channel said so.</summary>
    public DateTimeOffset? RetryAt { get; } = retryAt;
}
