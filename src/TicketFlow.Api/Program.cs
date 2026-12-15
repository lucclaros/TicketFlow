using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scalar.AspNetCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Auth;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Api.Infrastructure;
using TicketFlow.Api.Infrastructure.Cli;

var isCommand = args is ["users", ..];

// Command arguments are not configuration keys.
var builder = WebApplication.CreateBuilder(isCommand ? [] : args);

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

    return string.IsNullOrWhiteSpace(connectionString)
        ? throw new InvalidOperationException("Connection string 'TicketFlow' is not configured. See README.md.")
        : NpgsqlDataSource.Create(connectionString);
});

builder.Services.AddDbContext<AppDbContext>(
    (services, options) => options.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>()));

builder.Services.AddIdentityAndSession(builder.Environment);
builder.Services.AddScoped<AccountService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<TicketReader>();
builder.Services.AddAuthenticationRateLimit();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

// Fail at startup, not on the first request, when the connection string is missing or malformed.
app.Services.GetRequiredService<NpgsqlDataSource>();

if (isCommand)
{
    return await UsersCommand.RunAsync(args, app.Services, new ConsolePasswordReader(), Console.Out);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAccountHeader();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapControllers();

await app.RunAsync();
return 0;
