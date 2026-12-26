using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Pgvector.Npgsql;
using Scalar.AspNetCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Api.Features.Auth;
using TicketFlow.Api.Features.GitHubIssues;
using TicketFlow.Api.Features.Notifications;
using TicketFlow.Api.Features.Health;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Api.Features.SimilarTickets;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Api.Infrastructure;
using TicketFlow.Api.Infrastructure.Cli;

var isCommand = args is ["users" or "database" or "demo" or "tickets", ..];

// Command arguments are not configuration keys.
var builder = WebApplication.CreateBuilder(isCommand ? [] : args);

if (isCommand)
{
    // EF reports the missing history table of a new database as a failed command; that is expected.
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);
}

builder.Services.AddControllers(options => options.Filters.Add<AntiforgeryFilter>());
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi(options =>
{
    options.AddOperationTransformer<AntiforgeryOpenApiTransformer>();
    options.AddOperationTransformer<EnumNameOpenApiTransformer>();
});

// Resolved lazily so that configuration added by the host (including tests) is taken into account.
builder.Services.AddSingleton(services =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("TicketFlow");

    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Connection string 'TicketFlow' is not configured. See README.md.");
    }

    // pgvector's types, for the embeddings of the ai schema. EF Core's UseVector below only configures the
    // data sources that EF Core builds itself, and this one is built here.
    var dataSource = new NpgsqlDataSourceBuilder(connectionString);
    dataSource.UseVector();
    return dataSource.Build();
});

builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql.UseVector()));

// Keys that protect cookies survive restarts when a directory is configured (the container image does).
if (builder.Configuration["DataProtection:KeysDirectory"] is { Length: > 0 } keysDirectory)
{
    builder.Services.AddDataProtection()
        .SetApplicationName("TicketFlow")
        .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
}

builder.Services.AddIdentityAndSession(builder.Environment, builder.Configuration);
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<AccessTokenService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<TicketReader>();
builder.Services.AddScoped<KbDocumentService>();
builder.Services.AddRateLimitPolicies();
builder.Services.AddAiRuns();
builder.Services.AddSimilarTickets();
builder.Services.AddGitHubIssues();
builder.Services.AddNotifications();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>(HealthCheckNames.Database, timeout: TimeSpan.FromSeconds(5))
    .AddCheck<AiServiceHealthCheck>(
        HealthCheckNames.Ai, failureStatus: HealthStatus.Degraded, timeout: TimeSpan.FromSeconds(3));

var app = builder.Build();

// Fail at startup, not on the first request, when the connection string is missing or malformed.
app.Services.GetRequiredService<NpgsqlDataSource>();

if (isCommand)
{
    return args[0] switch
    {
        "users" => await UsersCommand.RunAsync(args, app.Services, new ConsolePasswordReader(), Console.Out),
        "database" => await DatabaseCommand.RunAsync(args, app.Services, Console.Out),
        "tickets" => await TicketsCommand.RunAsync(args, app.Services, TimeProvider.System, Console.Out),
        _ => await DemoCommand.RunAsync(
            args, app.Services, new ConsolePasswordReader(), Environment.GetEnvironmentVariable, TimeProvider.System, Console.Out),
    };
}

// The container image carries the built web app in wwwroot. Development uses the Vite server instead.
var servesWebApp = app.Environment.WebRootPath is { } webRoot && File.Exists(Path.Combine(webRoot, "index.html"));

app.UseExceptionHandler();
app.UseStatusCodePages();

if (servesWebApp)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseRouting();
app.UseAuthentication();
app.UseAccessTokenRules();

// After authentication, so the AI runs' limit counts per user.
app.UseRateLimiter();
app.UseAccountHeader();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapControllers();

if (servesWebApp)
{
    // Client-side routes load the app; unknown API paths keep answering 404.
    app.MapFallbackToFile("/{*path:regex(^(?!api(/|$)).*$)}", "index.html");
}

await app.RunAsync();
return 0;
