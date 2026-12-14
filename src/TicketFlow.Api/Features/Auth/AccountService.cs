using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.Auth;

/// <summary>Creates accounts. Shared by public registration and the local command line.</summary>
public sealed class AccountService(AppDbContext database, UserManager<ApplicationUser> users)
{
    /// <summary>Creates the user and assigns the role atomically.</summary>
    public async Task<IdentityResult> CreateAsync(
        string email,
        string displayName,
        string password,
        string role,
        CancellationToken cancellationToken = default)
    {
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email.Trim(),
            Email = email.Trim(),
            DisplayName = displayName.Trim(),
        };

        // Identity saves the user and the role separately, so both go in one transaction.
        // Disposing it without a commit, including on an exception, rolls everything back.
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            var result = await users.CreateAsync(user, password);
            if (result.Succeeded)
            {
                result = await users.AddToRoleAsync(user, role);
            }

            if (result.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another request registered the same email between the check and the insert.
            return IdentityResult.Failed(users.ErrorDescriber.DuplicateEmail(email));
        }
    }
}
