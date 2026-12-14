using Npgsql;
using Scalar.AspNetCore;
using TicketFlow.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

// Resolved lazily so that configuration added by the host (including tests) is taken into account.
builder.Services.AddSingleton(services =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("TicketFlow");

    return string.IsNullOrWhiteSpace(connectionString)
        ? throw new InvalidOperationException("Connection string 'TicketFlow' is not configured. See README.md.")
        : NpgsqlDataSource.Create(connectionString);
});

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

// Fail at startup, not on the first request, when the connection string is missing or malformed.
app.Services.GetRequiredService<NpgsqlDataSource>();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapControllers();

app.Run();
