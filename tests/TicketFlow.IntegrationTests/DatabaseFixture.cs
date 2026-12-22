using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.IntegrationTests;

[assembly: AssemblyFixture(typeof(DatabaseFixture))]

namespace TicketFlow.IntegrationTests;

/// <summary>Applies the migrations to the test database once, before any test runs.</summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await using var context = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(TestDatabase.ConnectionString, npgsql => npgsql.UseVector())
                .Options);
        await context.Database.MigrateAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
