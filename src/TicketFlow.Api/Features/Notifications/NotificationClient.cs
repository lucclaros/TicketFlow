using System.Net;
using Microsoft.Extensions.Options;

namespace TicketFlow.Api.Features.Notifications;

/// <summary>
/// Writes to the channel. The address of the webhook is a secret, so it is never in a message of an exception or a
/// log, and nothing that the channel answered is either.
/// </summary>
public sealed class NotificationClient(HttpClient http, IOptions<NotificationOptions> options, TimeProvider clock)
{
    /// <summary>Discord's flag that leaves out the preview of a link, which it would have to visit.</summary>
    private const int SuppressEmbeds = 1 << 2;

    public async Task SendAsync(string text, CancellationToken cancellationToken)
    {
        // Our own words need none of this, but a later message may say more.
        var (query, message) = options.Value.Channel == NotificationChannel.Discord
            // Without "wait", Discord also accepts a message that it then does not store.
            ? ("?wait=true", (object)new
            {
                content = text,
                allowed_mentions = new { parse = Array.Empty<string>() },
                flags = SuppressEmbeds,
            })
            : ("", new { text = EscapeForSlack(text), mrkdwn = false });
        using var request = new HttpRequestMessage(
            HttpMethod.Post, new Uri(options.Value.WebhookUrl!).GetLeftPart(UriPartial.Path) + query)
        {
            Content = JsonContent.Create(message),
        };
        request.Headers.UserAgent.ParseAdd("TicketFlow");

        try
        {
            // The status says it all. Reading the rest could fail after the message arrived.
            using var response = await http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.NoContent))
            {
                throw Failure(response);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Unclear("It took too long.");
        }
        catch (HttpRequestException error)
        {
            var detail = $"No answer: {error.HttpRequestError}.";
            throw error.HttpRequestError is HttpRequestError.NameResolutionError
                or HttpRequestError.ConnectionError
                or HttpRequestError.SecureConnectionError
                or HttpRequestError.ProxyTunnelError
                // There was no connection to send it over.
                ? new NotificationException(
                    NotificationErrors.Unavailable, canRetry: true, mayHaveArrived: false, detail)
                : Unclear(detail);
        }
    }

    /// <summary>Slack's three characters with a meaning: without them there is no mention, such as &lt;!channel&gt;.</summary>
    public static string EscapeForSlack(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal);

    private NotificationException Failure(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        var detail = $"HTTP {status}.";
        var retryAt = response.Headers.RetryAfter is { } wait ? wait.Date ?? clock.GetUtcNow() + wait.Delta : null;
        return status switch
        {
            429 => new(NotificationErrors.RateLimited, canRetry: true, mayHaveArrived: false, detail, retryAt),
            503 => new(NotificationErrors.Unavailable, canRetry: true, mayHaveArrived: false, detail, retryAt),
            408 or >= 500 or (>= 200 and < 300) => Unclear(detail, retryAt),
            // A redirect too: it is not followed.
            _ => new(NotificationErrors.Refused, canRetry: false, mayHaveArrived: false, detail),
        };
    }

    private static NotificationException Unclear(string detail, DateTimeOffset? retryAt = null) =>
        new(NotificationErrors.Unavailable, canRetry: true, mayHaveArrived: true, detail, retryAt);
}
