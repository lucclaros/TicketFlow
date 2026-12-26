using System.Text.RegularExpressions;

namespace TicketFlow.Api.Features.Notifications;

public enum NotificationMode
{
    Off,

    /// <summary>Stores the message that it would send, and sends nothing.</summary>
    Demo,

    /// <summary>Sends real messages.</summary>
    Live,
}

/// <summary>Stored as a number.</summary>
public enum NotificationChannel
{
    Slack = 1,
    Discord = 2,
}

/// <summary>Where notifications go (AD-13). Only the configuration says it: never a model, a run or a request.</summary>
public sealed partial class NotificationOptions
{
    public const string Section = "Notifications";
    public const int PublicUrlMaxLength = 200;

    public NotificationMode Mode { get; set; }

    public NotificationChannel? Channel { get; set; }

    /// <summary>
    /// A secret: whoever has it can write to the channel. From an environment variable or the user secrets, never from
    /// a file of the repository. It is text and not an address, because the error about a bad address would repeat it.
    /// </summary>
    public string? WebhookUrl { get; set; }

    /// <summary>TicketFlow's own address, for a link to the ticket. Without it, the message only has its number.</summary>
    public string? PublicUrl { get; set; }

    /// <summary>How often it looks for notifications to try again.</summary>
    public int PollSeconds { get; set; } = 10;

    /// <summary>A webhook of that channel, or a fake one on this machine: a message goes nowhere else.</summary>
    public static bool IsAllowedWebhook(NotificationChannel? channel, string? webhook)
    {
        if (!IsPlainAddress(webhook, out var url))
        {
            return false;
        }

        return url.IsLoopback || (url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && channel switch
        {
            NotificationChannel.Slack => url.Host == "hooks.slack.com" && SlackPath().IsMatch(url.AbsolutePath),
            NotificationChannel.Discord => url.Host == "discord.com" && DiscordPath().IsMatch(url.AbsolutePath),
            _ => false,
        });
    }

    internal static bool IsPublicUrl(string url) => url.Length <= PublicUrlMaxLength && IsPlainAddress(url, out _);

    private static bool IsPlainAddress(string? text, out Uri url) =>
        Uri.TryCreate(text, UriKind.Absolute, out url!)
        && url is { UserInfo: "", Query: "", Fragment: "" }
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);

    [GeneratedRegex(@"^/services/[A-Za-z0-9]+/[A-Za-z0-9]+/[A-Za-z0-9]+\z")]
    private static partial Regex SlackPath();

    [GeneratedRegex(@"^/api/(v[0-9]{1,2}/)?webhooks/[0-9]+/[A-Za-z0-9_-]+\z")]
    private static partial Regex DiscordPath();
}
