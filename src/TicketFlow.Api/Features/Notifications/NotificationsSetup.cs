using Microsoft.Extensions.Options;

namespace TicketFlow.Api.Features.Notifications;

public static class NotificationsSetup
{
    public static IServiceCollection AddNotifications(this IServiceCollection services)
    {
        // No message repeats a value: one of them could be the webhook's address.
        services.AddOptions<NotificationOptions>()
            .BindConfiguration(NotificationOptions.Section)
            .Validate(o => Enum.IsDefined(o.Mode), "Notifications:Mode must be Off, Demo or Live.")
            .Validate(
                o => o.Mode == NotificationMode.Off || (o.Channel is { } channel && Enum.IsDefined(channel)),
                "Notifications:Channel must be Slack or Discord. See README.md.")
            .Validate(
                o => o.Mode != NotificationMode.Live || NotificationOptions.IsAllowedWebhook(o.Channel, o.WebhookUrl),
                "Notifications:Mode Live needs Notifications:WebhookUrl, a webhook of the channel. See README.md.")
            .Validate(
                o => string.IsNullOrEmpty(o.PublicUrl) || NotificationOptions.IsPublicUrl(o.PublicUrl),
                $"Notifications:PublicUrl must be an http or https address of {NotificationOptions.PublicUrlMaxLength} characters at most.")
            .Validate(o => o.PollSeconds is >= 1 and <= 300, "Notifications:PollSeconds must be between 1 and 300.")
            .ValidateOnStart();

        services.AddSingleton<NotificationQueue>();
        services.AddHostedService<NotificationSender>();
        services.AddHttpClient<NotificationClient>(http => http.Timeout = NotificationSender.TimeLimit)
            // A redirect would carry the message somewhere that nobody configured.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
            })
            // They write the address of each request, which here is the secret.
            .RemoveAllLoggers();

        return services;
    }
}
