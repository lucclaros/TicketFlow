using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TicketFlow.Api.Features.Notifications;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The announcement of an escalation (AD-13) against a fake channel in this process, with made up webhooks. No request
/// leaves it.
/// </summary>
[Collection(nameof(AiRunTests))]
public sealed class EscalationNotificationTests : IAsyncLifetime
{
    private const string SlackSecret = "FakeSlackSecretForTests";
    private const string DiscordSecret = "fake-discord-secret_for-tests";
    private const string Slack = $"https://hooks.slack.com/services/T0FAKE/B0FAKE/{SlackSecret}";
    private const string Discord = $"https://discord.com/api/webhooks/1234567890/{DiscordSecret}";
    private const string Reason = "Many people. @everyone <!channel> rita@example.com";

    private readonly FakeChannel _channel = new();
    private readonly StubAiService _stub = new();
    private readonly CapturedLogs _logs = new();
    private readonly List<ApiFactory> _factories = [];
    private ApiFactory _factory = null!;
    private Person _requester = null!;
    private Person _agent = null!;
    private Person _admin = null!;
    private Guid _ticket;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await Sql.ExecuteAsync(
            """
            DELETE FROM "AiRuns" WHERE "Status" = 1;
            UPDATE "EscalationNotifications" SET "Status" = 3, "NextAttemptAt" = NULL WHERE "Status" = 1;
            """);
        await UseAsync(Settings("Live"));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var factory in _factories)
        {
            await factory.DisposeAsync();
        }

        Assert.DoesNotContain(_logs.Entries, e => e.Contains(SlackSecret) || e.Contains(DiscordSecret));
    }

    [Fact]
    public async Task An_approved_escalation_is_announced_without_anything_that_people_or_the_model_wrote()
    {
        var proposal = await ProposeAsync();
        Assert.Equal(JsonValueKind.Null, (await NotificationAsync()).ValueKind);
        // The approver knows beforehand that others will hear of it.
        Assert.Equal(("Slack", false), await NextAsync());

        await ApproveAsync(proposal);
        var notification = await UntilAsync("Sent");

        var number = (await _agent.TicketAsync(_ticket)).GetProperty("number").GetInt64();
        var text = $"Ticket {number} was escalated in TicketFlow: its priority is now Urgent.";
        var (url, body) = Assert.Single(_channel.Messages);
        Assert.Equal(Slack, url);
        Assert.Equal(["text", "mrkdwn"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal((text, false), (Value(body, "text"), body.GetProperty("mrkdwn").GetBoolean()));
        Assert.Equal(("Slack", text), (Value(notification, "channel"), Value(notification, "text")));
        Assert.Equal(1, notification.GetProperty("attempts").GetInt32());
        Assert.False(notification.GetProperty("mayBeRepeated").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, notification.GetProperty("sentAt").ValueKind);
        Assert.Contains(_logs.Entries, e => e.Contains("was announced on Slack"));
    }

    [Fact]
    public async Task Discord_gets_a_message_that_notifies_nobody_with_a_link_to_the_ticket()
    {
        await UseAsync(Settings("Live", "Discord", Discord, publicUrl: "https://tickets.example.com/app/"));

        await EscalateAsync();
        await UntilAsync("Sent");

        var (url, body) = Assert.Single(_channel.Messages);
        Assert.Equal(Discord + "?wait=true", url);
        Assert.Equal(["content", "allowed_mentions", "flags"], body.EnumerateObject().Select(p => p.Name));
        Assert.EndsWith($"now Urgent.\nhttps://tickets.example.com/app/tickets/{_ticket}", Value(body, "content"));
        Assert.Empty(body.GetProperty("allowed_mentions").GetProperty("parse").EnumerateArray());
        Assert.Equal(4, body.GetProperty("flags").GetInt32());
    }

    [Fact]
    public void Slack_never_reads_a_mention_in_the_text() => Assert.Equal(
        "&lt;!channel&gt; &lt;@U1&gt; a &amp;amp; b", NotificationClient.EscapeForSlack("<!channel> <@U1> a &amp; b"));

    [Fact]
    public async Task After_a_lost_answer_it_is_sent_again_and_the_page_says_that_it_may_be_there_twice()
    {
        _channel.OnMessage = _ => throw new HttpRequestException(HttpRequestError.ResponseEnded);
        await EscalateAsync();
        var waiting = await UntilErrorAsync(NotificationErrors.Unavailable);
        Assert.Equal("Queued", Value(waiting, "status"));
        AssertWaits(waiting, 60);

        _channel.OnMessage = null;
        await RetryNowAsync();
        var sent = await UntilAsync("Sent");

        Assert.True(sent.GetProperty("mayBeRepeated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, sent.GetProperty("error").ValueKind);
        Assert.Equal(2, _channel.Messages.Count);
    }

    [Fact]
    public async Task Without_a_clear_answer_it_is_sent_three_times_at_most_and_never_looks_failed_for_sure()
    {
        _channel.OnMessage = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);
        await EscalateAsync();
        for (var attempt = 1; attempt < NotificationSender.MaxUnclearAttempts; attempt++)
        {
            await UntilWaitingAsync(attempt);
            await RetryNowAsync();
        }

        var notification = await UntilAsync("Unconfirmed");

        Assert.Equal(NotificationErrors.Unavailable, Value(notification, "errorCode"));
        Assert.Equal(JsonValueKind.Null, notification.GetProperty("sentAt").ValueKind);
        Assert.Equal(3, _channel.Messages.Count);
    }

    [Fact]
    public async Task When_it_surely_did_not_arrive_it_is_tried_for_longer_and_then_it_failed()
    {
        _channel.OnMessage = _ => throw new HttpRequestException(HttpRequestError.ConnectionError);
        await EscalateAsync();
        for (var attempt = 1; attempt < NotificationSender.MaxAttempts; attempt++)
        {
            await UntilWaitingAsync(attempt);
            await RetryNowAsync();
        }

        await UntilAsync("Failed");
        Assert.Equal(NotificationSender.MaxAttempts, _channel.Messages.Count);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(400)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(410)]
    public async Task A_refusal_is_final_and_a_redirect_is_one(int status)
    {
        _channel.OnMessage = _ =>
        {
            var answer = new HttpResponseMessage((HttpStatusCode)status);
            answer.Headers.Location = new Uri("https://evil.test/");
            return answer;
        };
        await EscalateAsync();

        var notification = await UntilAsync("Failed");

        Assert.Equal(
            (NotificationErrors.Refused, NotificationErrors.Describe(NotificationErrors.Refused)),
            (Value(notification, "errorCode"), Value(notification, "error")));
        Assert.Single(_channel.Messages);
    }

    [Theory]
    [InlineData(429, "600", NotificationErrors.RateLimited, 600)]
    [InlineData(429, null, NotificationErrors.RateLimited, 60)]
    [InlineData(429, "99999999", NotificationErrors.RateLimited, 86400)]
    [InlineData(503, "120", NotificationErrors.Unavailable, 120)]
    [InlineData(500, null, NotificationErrors.Unavailable, 60)]
    public async Task What_may_work_later_is_tried_again_when_the_channel_says(
        int status, string? retryAfter, string code, int seconds)
    {
        _channel.OnMessage = _ =>
        {
            var answer = new HttpResponseMessage((HttpStatusCode)status);
            if (retryAfter is not null)
            {
                answer.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
            }

            return answer;
        };
        await EscalateAsync();

        var notification = await UntilErrorAsync(code);
        Assert.Equal("Queued", Value(notification, "status"));
        AssertWaits(notification, seconds);
    }

    [Fact]
    public async Task A_restart_in_the_middle_leaves_it_said_that_it_may_have_arrived()
    {
        var arrived = new TaskCompletionSource();
        _channel.OnMessageAsync = async token =>
        {
            arrived.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage();
        };
        await EscalateAsync();
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        await _factory.DisposeAsync();

        _channel.OnMessageAsync = null;
        var ticket = _ticket;
        await UseAsync(Settings("Live"));
        _ticket = ticket;
        // Its lease is not over: the first process could still be sending it.
        await Task.Delay(1500, Token);
        Assert.Equal("Queued", Value(await NotificationAsync(_admin), "status"));
        Assert.Single(_channel.Messages);

        await RetryNowAsync();
        var sent = await UntilNotificationAsync(n => Value(n, "status") == "Sent", _admin);
        Assert.True(sent.GetProperty("mayBeRepeated").GetBoolean());
        Assert.Equal(2, _channel.Messages.Count);
    }

    [Fact]
    public async Task A_channel_that_hangs_delays_nobody_and_old_news_are_not_sent()
    {
        var first = new TaskCompletionSource();
        _channel.OnMessageAsync = async token =>
        {
            first.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage();
        };
        await EscalateAsync();
        await first.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);

        // The ticket can still be changed at once, and so can others be escalated.
        var started = DateTime.UtcNow;
        await Expect.StatusAsync(HttpStatusCode.OK, await _admin.AssignAsync(_ticket, _admin.Id));
        _ticket = await _requester.OpenTicketAsync();
        await EscalateAsync();
        Assert.True(DateTime.UtcNow - started < NotificationSender.TimeLimit / 2);
        Assert.Equal("Queued", Value(await NotificationAsync(), "status"));

        // Its API was down for a day.
        await _factory.DisposeAsync();
        _channel.OnMessageAsync = null;
        await Sql.ExecuteAsync(
            $"""
            UPDATE "EscalationNotifications" SET "CreatedAt" = now() - interval '25 hours', "NextAttemptAt" = now()
            WHERE "TicketId" = '{_ticket}'
            """);
        var before = _channel.Messages.Count;
        var ticket = _ticket;
        await UseAsync(Settings("Live"));
        _ticket = ticket;
        var old = await UntilNotificationAsync(n => Value(n, "status") == "Failed", _admin);
        Assert.Equal(NotificationErrors.Expired, Value(old, "errorCode"));
        Assert.Equal(before, _channel.Messages.Count);
    }

    [Fact]
    public async Task Demo_mode_keeps_the_message_and_never_sends_it()
    {
        await UseAsync(Settings("Demo", "Discord", webhook: null));
        await EscalateAsync();

        var kept = await NotificationAsync();
        Assert.Equal(("Demo", "Discord"), (Value(kept, "status"), Value(kept, "channel")));
        Assert.Equal(("Discord", true), await NextAsync());
        Assert.StartsWith("Ticket ", Value(kept, "text"));
        Assert.All(
            new[] { "sentAt", "nextAttemptAt", "error" },
            field => Assert.Equal(JsonValueKind.Null, kept.GetProperty(field).ValueKind));

        var ticket = _ticket;
        await UseAsync(Settings("Live"));
        _ticket = ticket;
        await Task.Delay(1500, Token);
        Assert.Equal("Demo", Value(await NotificationAsync(_admin), "status"));
        Assert.Empty(_channel.Messages);
    }

    [Fact]
    public async Task By_default_it_is_off_and_what_waited_says_so()
    {
        _channel.OnMessage = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        await EscalateAsync();
        await UntilErrorAsync(NotificationErrors.Unavailable);
        var waiting = _ticket;

        await UseAsync(Settings("Off", channel: null, webhook: null));
        await EscalateAsync();
        Assert.Equal(JsonValueKind.Null, (await NotificationAsync()).ValueKind);

        Assert.Null(await NextAsync());

        _ticket = waiting;
        var off = await NotificationAsync(_admin);
        Assert.Equal(("Queued", NotificationErrors.Off), (Value(off, "status"), Value(off, "errorCode")));
        Assert.Equal(JsonValueKind.Null, off.GetProperty("nextAttemptAt").ValueKind);
        await Sql.ExecuteAsync(
            $"""
            UPDATE "EscalationNotifications" SET "CreatedAt" = now() - interval '25 hours' WHERE "TicketId" = '{_ticket}'
            """);
        Assert.Equal("Failed", Value(await NotificationAsync(_admin), "status"));
    }

    [Fact]
    public async Task Approvals_at_once_announce_it_once_and_a_rejection_never_does()
    {
        var proposal = await ProposeAsync();
        var url = $"/api/ai/proposals/{proposal.GetProperty("id").GetGuid()}";
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(
            i => (i % 2 == 0 ? _agent : _admin).SendAsync(HttpMethod.Post, $"{url}/approve", new { })));
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        await UntilAsync("Sent");

        _ticket = await _requester.OpenTicketAsync();
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));
        proposal = await ProposeAsync();
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.SendAsync(
            HttpMethod.Post, $"/api/ai/proposals/{proposal.GetProperty("id").GetGuid()}/reject", new { }));
        await Task.Delay(1500, Token);
        Assert.Equal(JsonValueKind.Null, (await NotificationAsync()).ValueKind);
        Assert.Single(_channel.Messages);
    }

    [Fact]
    public async Task Only_support_staff_sees_it()
    {
        await EscalateAsync();
        var url = $"/api/tickets/{_ticket}/escalation-notification";

        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync(url, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.Client.GetAsync(url, Token)).StatusCode);
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ticket_not_found",
            await _agent.Client.GetAsync($"/api/tickets/{Guid.NewGuid()}/escalation-notification", Token));
        Assert.DoesNotContain(
            "hooks.slack.com", await _agent.Client.GetStringAsync(url, Token), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Slack", Slack, true)]
    [InlineData("Discord", Discord, true)]
    [InlineData("Discord", "https://discord.com/api/v10/webhooks/1/a-b_c", true)]
    [InlineData("Slack", "http://127.0.0.1:9000/anything", true)]
    [InlineData("Slack", Discord, false)]
    [InlineData("Discord", Slack, false)]
    [InlineData("Slack", "http://hooks.slack.com/services/T0/B0/x", false)]
    [InlineData("Slack", "https://hooks.slack.com:8443/services/T0/B0/x", false)]
    [InlineData("Slack", "https://hooks.slack.com.evil.test/services/T0/B0/x", false)]
    [InlineData("Slack", "https://user@hooks.slack.com/services/T0/B0/x", false)]
    [InlineData("Slack", "https://hooks.slack.com/services/T0/B0/x?a=1", false)]
    [InlineData("Slack", "https://hooks.slack.com/services/../x", false)]
    [InlineData("Discord", "https://discord.com/api/webhooks/1/a/github", false)]
    [InlineData("Discord", "https://evil.test/api/webhooks/1/a", false)]
    [InlineData("Slack", "file:///c:/x", false)]
    [InlineData("Slack", "not an address", false)]
    [InlineData("Slack", null, false)]
    [InlineData(null, Slack, false)]
    public void Only_a_webhook_of_the_channel_or_this_machine_is_accepted(string? channel, string? url, bool accepted) =>
        Assert.Equal(accepted, NotificationOptions.IsAllowedWebhook(
            channel is null ? null : Enum.Parse<NotificationChannel>(channel), url));

    [Theory]
    [InlineData("Notifications:WebhookUrl", null, "needs Notifications:WebhookUrl")]
    [InlineData("Notifications:WebhookUrl", $"https://evil.test/{SlackSecret}", "needs Notifications:WebhookUrl")]
    [InlineData("Notifications:WebhookUrl", $"https://[{SlackSecret}", "needs Notifications:WebhookUrl")]
    [InlineData("Notifications:Channel", null, "must be Slack or Discord")]
    [InlineData("Notifications:Channel", "7", "must be Slack or Discord")]
    [InlineData("Notifications:Mode", "7", "must be Off, Demo or Live")]
    [InlineData("Notifications:PublicUrl", "ftp://example.com", "must be an http or https address")]
    [InlineData("Notifications:PollSeconds", "0", "must be between 1 and 300")]
    public void A_configuration_that_makes_no_sense_stops_the_start(string key, string? value, string message)
    {
        var settings = Settings("Live");
        settings[key] = value;
        using var factory = new ApiFactory(
            TestDatabase.ConnectionString, logs: _logs, settings: settings, channel: _channel);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(message, error.ToString());
        Assert.DoesNotContain(SlackSecret, error.ToString());
    }

    private static Dictionary<string, string?> Settings(
        string mode, string? channel = "Slack", string? webhook = Slack, string? publicUrl = null) => new()
        {
            ["AiRuns:DispatcherEnabled"] = "true",
            ["AiRuns:PollSeconds"] = "1",
            ["AiService:BaseUrl"] = "http://ai.test",
            ["AiService:ServiceKey"] = "notification-test-service-key-0123456789-abc",
            ["Notifications:Mode"] = mode,
            ["Notifications:Channel"] = channel,
            ["Notifications:WebhookUrl"] = webhook,
            ["Notifications:PublicUrl"] = publicUrl,
            ["Notifications:PollSeconds"] = "1",
        };

    /// <summary>Stops the API that runs, and starts another with this configuration, new people and a new ticket.</summary>
    private async Task UseAsync(Dictionary<string, string?> settings)
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        _factory = new ApiFactory(
            TestDatabase.ConnectionString, logs: _logs, settings: settings, aiService: _stub, channel: _channel);
        _factories.Add(_factory);
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex");
        _admin = await Person.SignInAsync(_factory, Roles.Administrator, "Ada");
        _ticket = await _requester.OpenTicketAsync();
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));
    }

    private async Task EscalateAsync() => await ApproveAsync(await ProposeAsync());

    private async Task ApproveAsync(JsonElement proposal) => await Expect.StatusAsync(
        HttpStatusCode.OK,
        await _admin.SendAsync(
            HttpMethod.Post, $"/api/ai/proposals/{proposal.GetProperty("id").GetGuid()}/approve", new { }));

    private async Task<JsonElement> ProposeAsync()
    {
        var version = await _admin.VersionAsync(_ticket);
        _stub.OnRun = (_, _) =>
        {
            var answer = StubAiService.Succeeded();
            answer["result"] = StubAiService.Triage();
            answer["ticketVersion"] = version;
            answer["proposals"] = new[]
            {
                new { kind = "escalate", ticketId = _ticket, payload = new { reason = Reason }, rationale = "Urgent." },
            };
            return Task.FromResult(StubAiService.Answer(answer));
        };
        var started = await Expect.StatusAsync(
            HttpStatusCode.Accepted,
            await _admin.SendAsync(HttpMethod.Post, $"/api/tickets/{_ticket}/ai/runs", new { kind = "Triage" }));
        JsonElement run = default;
        await UntilAsync(async () =>
        {
            run = await _admin.Client.GetFromJsonElementAsync($"/api/ai/runs/{started.GetProperty("id").GetGuid()}", Token);
            return Value(run, "status") is "Succeeded" or "Failed";
        });
        return Assert.Single(run.GetProperty("proposals").EnumerateArray());
    }

    private async Task<JsonElement> NotificationAsync(Person? reader = null) =>
        (await (reader ?? _agent).Client.GetFromJsonElementAsync(
            $"/api/tickets/{_ticket}/escalation-notification", Token)).GetProperty("notification");

    /// <summary>What approving an escalation would do now, or null when it announces nothing.</summary>
    private async Task<(string?, bool)?> NextAsync()
    {
        var next = (await _agent.Client.GetFromJsonElementAsync(
            $"/api/tickets/{_ticket}/escalation-notification", Token)).GetProperty("next");
        return next.ValueKind == JsonValueKind.Null
            ? null
            : (Value(next, "channel"), next.GetProperty("demo").GetBoolean());
    }

    private Task<JsonElement> UntilAsync(string status) => UntilNotificationAsync(n => Value(n, "status") == status);

    private Task<JsonElement> UntilErrorAsync(string code) => UntilNotificationAsync(n => Value(n, "errorCode") == code);

    /// <summary>Until that many attempts are over, and not only started.</summary>
    private Task UntilWaitingAsync(int attempts) => UntilNotificationAsync(
        n => n.GetProperty("attempts").GetInt32() == attempts && _channel.Messages.Count == attempts
            && Value(n, "errorCode") is not null
            && n.GetProperty("nextAttemptAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddSeconds(
                Math.Min(60 * Math.Pow(2, attempts - 1), 3600) - 20)
            // The lease is two minutes, like the wait after the second attempt: only the stored answer moves it.
            && _logs.Entries.Count(e => e.Contains($"The escalation of ticket {_ticket} was not announced")) >= attempts);

    private async Task<JsonElement> UntilNotificationAsync(Func<JsonElement, bool> condition, Person? reader = null)
    {
        JsonElement notification = default;
        await UntilAsync(async () => condition(notification = await NotificationAsync(reader)));
        return notification;
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "It did not happen in 30 s.");
            await Task.Delay(50, Token);
        }
    }

    private static void AssertWaits(JsonElement notification, int seconds) => Assert.InRange(
        (notification.GetProperty("nextAttemptAt").GetDateTimeOffset() - DateTimeOffset.UtcNow).TotalSeconds,
        seconds - 15, seconds + 1);

    /// <summary>As if the wait were over.</summary>
    private Task RetryNowAsync() => Sql.ExecuteAsync(
        $"""
        UPDATE "EscalationNotifications" SET "NextAttemptAt" = now() - interval '1 second'
        WHERE "TicketId" = '{_ticket}'
        """);

    private static string? Value(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object ? element.GetProperty(name).GetString() : null;

    private sealed class FakeChannel : HttpMessageHandler
    {
        public ConcurrentQueue<(string Url, JsonElement Body)> Messages { get; } = new();

        public Func<HttpRequestMessage, HttpResponseMessage>? OnMessage { get; set; }

        public Func<CancellationToken, Task<HttpResponseMessage>>? OnMessageAsync { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            Messages.Enqueue((request.RequestUri!.AbsoluteUri, body));
            return OnMessageAsync is { } answer
                ? await answer(cancellationToken)
                : OnMessage?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.OK);
        }

        // The client factory disposes the handlers it rotates. This one lives as long as its test.
        protected override void Dispose(bool disposing)
        {
        }
    }
}
