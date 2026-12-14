using System.ComponentModel.DataAnnotations;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Auth;
using TicketFlow.Domain;

namespace TicketFlow.Api.Infrastructure.Cli;

/// <summary>users create --email &lt;email&gt; --display-name &lt;name&gt; --role &lt;role&gt;</summary>
public static class UsersCommand
{
    private const string Usage =
        "Usage: users create --email <email> --display-name <name> --role <Administrator|SupportAgent>\n"
        + "The password is asked for interactively; it cannot be passed as an argument.";

    public static async Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        IPasswordReader passwords,
        TextWriter output)
    {
        if (!TryParse(args, out var email, out var displayName, out var role))
        {
            output.WriteLine(Usage);
            return 2;
        }

        var password = passwords.Read("Password: ");
        if (password is null)
        {
            output.WriteLine("Run this command in an interactive terminal so the password can be hidden.");
            return 2;
        }

        if (passwords.Read("Confirm password: ") != password)
        {
            output.WriteLine("The passwords do not match.");
            return 1;
        }

        var errors = Validate(email, displayName, password).ToList();
        if (errors.Count > 0)
        {
            errors.ForEach(output.WriteLine);
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<AccountService>()
            .CreateAsync(email, displayName, password, role);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                output.WriteLine(error.Description);
            }

            return 1;
        }

        output.WriteLine($"Created {role} account for {email}.");
        return 0;
    }

    private static bool TryParse(string[] args, out string email, out string displayName, out string role)
    {
        email = displayName = role = string.Empty;

        if (args is not ["users", "create", .. var options] || options.Length != 6)
        {
            return false;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < options.Length; i += 2)
        {
            values[options[i]] = options[i + 1];
        }

        if (!values.TryGetValue("--email", out var parsedEmail)
            || !values.TryGetValue("--display-name", out var parsedName)
            || !values.TryGetValue("--role", out var parsedRole)
            || parsedRole is not (Roles.Administrator or Roles.SupportAgent))
        {
            return false;
        }

        (email, displayName, role) = (parsedEmail, parsedName, parsedRole);
        return true;
    }

    /// <summary>The same limits that <see cref="RegisterRequest"/> applies to public registration.</summary>
    private static IEnumerable<string> Validate(string email, string displayName, string password)
    {
        if (email.Length > 256 || !new EmailAddressAttribute().IsValid(email))
        {
            yield return "Enter a valid email address.";
        }

        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > ApplicationUser.DisplayNameMaxLength)
        {
            yield return $"The display name must have 1 to {ApplicationUser.DisplayNameMaxLength} characters.";
        }

        if (password.Length is < PasswordRules.MinimumLength or > PasswordRules.MaximumLength)
        {
            yield return $"The password must have {PasswordRules.MinimumLength} to {PasswordRules.MaximumLength} characters.";
        }
    }
}
