using TicketFlow.Api.Infrastructure.Cli;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The demo data itself is checked against a separate database (see the README): seeding the shared
/// test database would change what other tests count.
/// </summary>
public sealed class CommandLineTests : IAsyncDisposable
{
    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString);

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task The_demo_command_only_accepts_seed()
    {
        var (exitCode, output) = await SeedAsync(["demo", "seed", "--password", "x"], null, []);

        Assert.Equal(2, exitCode);
        Assert.Contains("Usage", output);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task The_demo_command_refuses_to_run_without_a_password_it_can_hide(string? variable)
    {
        // An empty variable (as Compose passes when it is not set) counts as missing: no default exists.
        var (exitCode, output) = await SeedAsync(["demo", "seed"], variable, [null]);

        Assert.Equal(2, exitCode);
        Assert.Contains(DemoCommand.PasswordVariable, output);
    }

    [Fact]
    public async Task The_demo_command_rejects_a_short_password_and_never_prints_it()
    {
        var (exitCode, output) = await SeedAsync(["demo", "seed"], "too short", []);

        Assert.Equal(1, exitCode);
        Assert.DoesNotContain("too short", output);
    }

    [Fact]
    public async Task The_migrate_command_reports_a_database_that_is_up_to_date()
    {
        using var output = new StringWriter();

        var exitCode = await DatabaseCommand.RunAsync(["database", "migrate"], _factory.Services, output);

        Assert.Equal(0, exitCode);
        Assert.Contains("up to date", output.ToString());
    }

    private async Task<(int ExitCode, string Output)> SeedAsync(string[] args, string? variable, string?[] typed)
    {
        using var output = new StringWriter();
        var exitCode = await DemoCommand.RunAsync(
            args, _factory.Services, new Typed(typed), _ => variable, TimeProvider.System, output);
        return (exitCode, output.ToString());
    }

    private sealed class Typed(IEnumerable<string?> answers) : IPasswordReader
    {
        private readonly Queue<string?> _answers = new(answers);

        public string? Read(string prompt) => _answers.Dequeue();
    }
}
