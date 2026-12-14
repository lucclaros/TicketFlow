using System.Net.Http.Json;
using TicketFlow.Api.Features.Auth;

namespace TicketFlow.IntegrationTests;

/// <summary>Drives the authentication endpoints the way the web app does.</summary>
internal static class AuthClient
{
    public const string Password = "correct horse battery";

    public static string NewEmail(string prefix = "user") => $"{prefix}-{Guid.NewGuid():N}@example.test";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<string> GetAntiforgeryTokenAsync(this HttpClient client) =>
        (await client.GetFromJsonAsync<AntiforgeryResponse>("/api/auth/antiforgery", Token))!.Token;

    public static Task<HttpResponseMessage> PostWithTokenAsync(
        this HttpClient client, string url, string? antiforgeryToken, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = body is null ? null : JsonContent.Create(body),
        };

        if (antiforgeryToken is not null)
        {
            request.Headers.Add("X-XSRF-TOKEN", antiforgeryToken);
        }

        return client.SendAsync(request, Token);
    }

    public static async Task<HttpResponseMessage> RegisterAsync(this HttpClient client, string email) =>
        await client.PostWithTokenAsync(
            "/api/auth/register",
            await client.GetAntiforgeryTokenAsync(),
            new RegisterRequest(email, "Test User", Password));

    public static async Task<HttpResponseMessage> LoginAsync(
        this HttpClient client, string email, string password = Password) =>
        await client.PostWithTokenAsync(
            "/api/auth/login",
            await client.GetAntiforgeryTokenAsync(),
            new LoginRequest(email, password));
}
