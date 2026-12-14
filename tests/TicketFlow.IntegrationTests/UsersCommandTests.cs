using System.Net;
using System.Net.Http.Json;
using TicketFlow.Api.Features.Auth;
using TicketFlow.Api.Infrastructure.Cli;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

public sealed class UsersCommandTests : IAsyncDisposable
{
    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString);

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [InlineData(Roles.SupportAgent)]
    [InlineData(Roles.Administrator)]
    public async Task Creates_a_privileged_account_that_can_sign_in(string role)
    {
        var email = AuthClient.NewEmail();

        var (exitCode, output) = await RunAsync(Arguments(email, role), AuthClient.Password, AuthClient.Password);

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain(AuthClient.Password, output);
        using var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email)).StatusCode);
        var session = await client.GetFromJsonAsync<SessionResponse>(
            "/api/auth/me", TestContext.Current.CancellationToken);
        Assert.Equal(role, session!.Role);
    }

    [Fact]
    public async Task Rejects_passwords_passed_as_arguments_and_unknown_roles()
    {
        var withPassword = await RunAsync(
            [.. Arguments(AuthClient.NewEmail(), Roles.SupportAgent), "--password", "x"]);
        var requester = await RunAsync(Arguments(AuthClient.NewEmail(), Roles.Requester));

        Assert.Equal(2, withPassword.ExitCode);
        Assert.Equal(2, requester.ExitCode);
    }

    [Fact]
    public async Task Refuses_to_run_when_the_password_cannot_be_hidden()
    {
        var (exitCode, output) = await RunAsync(Arguments(AuthClient.NewEmail(), Roles.SupportAgent), [null]);

        Assert.Equal(2, exitCode);
        Assert.Contains("interactive terminal", output);
    }

    [Theory]
    [InlineData("long enough password", "a different password")]
    [InlineData("short", "short")]
    public async Task Does_not_create_the_account_when_the_password_is_unacceptable(string first, string second)
    {
        var email = AuthClient.NewEmail();

        var (exitCode, _) = await RunAsync(Arguments(email, Roles.SupportAgent), first, second);

        Assert.Equal(1, exitCode);
        using var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync(email, first)).StatusCode);
    }

    private static string[] Arguments(string email, string role) =>
        ["users", "create", "--email", email, "--display-name", "Support Person", "--role", role];

    private async Task<(int ExitCode, string Output)> RunAsync(string[] args, params string?[] passwords)
    {
        using var output = new StringWriter();
        var exitCode = await UsersCommand.RunAsync(args, _factory.Services, new FakePasswords(passwords), output);
        return (exitCode, output.ToString());
    }

    private sealed class FakePasswords(IEnumerable<string?> answers) : IPasswordReader
    {
        private readonly Queue<string?> _answers = new(answers);

        public string? Read(string prompt) => _answers.Dequeue();
    }
}
