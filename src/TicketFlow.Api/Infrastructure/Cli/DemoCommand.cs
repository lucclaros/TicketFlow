using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Auth;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Api.Features.SimilarTickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Infrastructure.Cli;

/// <summary>
/// demo seed: fictitious accounts and tickets, and synthetic knowledge-base documents, for demonstrations. Running it
/// again adds only what is missing, and never changes an existing account, ticket or document.
/// </summary>
public static class DemoCommand
{
    public const string PasswordVariable = "TICKETFLOW_DEMO_PASSWORD";

    private sealed record Person(string Key, string Email, string Name, string Role);

    private static readonly Person[] People =
    [
        new("admin", "morgan.admin@example.com", "Morgan Admin", Roles.Administrator),
        new("sam", "sam.agent@example.com", "Sam Agent", Roles.SupportAgent),
        new("priya", "priya.agent@example.com", "Priya Agent", Roles.SupportAgent),
        new("alex", "alex.rivera@example.com", "Alex Rivera", Roles.Requester),
        new("jamie", "jamie.chen@example.com", "Jamie Chen", Roles.Requester),
        new("taylor", "taylor.brooks@example.com", "Taylor Brooks", Roles.Requester),
    ];

    private const int Hardware = 1, Software = 2, Network = 3, Access = 4, Other = 5;

    /// <summary>One thing that happened to a ticket, some hours before the command ran.</summary>
    private sealed record Step(double HoursAgo, string Who, string Kind, string? Text = null);

    private sealed record Scenario(
        string Requester, string Title, string Description, int Category, TicketPriority Priority,
        double HoursAgo, params Step[] Steps);

    private static Step Take(double h, string who) => new(h, who, "take");

    private static Step Start(double h, string who) => new(h, who, "start");

    private static Step Say(double h, string who, string text) => new(h, who, "say", text);

    private static Step Ask(double h, string who, string text) => new(h, who, "ask", text);

    private static Step Resolve(double h, string who, string text) => new(h, who, "resolve", text);

    private static Step Close(double h, string who) => new(h, who, "close");

    private static readonly Scenario[] Scenarios =
    [
        new("alex", "Laptop will not boot after the latest update",
            "The screen stays black after the manufacturer logo. I tried holding the power button for ten seconds.",
            Hardware, TicketPriority.High, 6),
        new("jamie", "Cannot connect to the office VPN from home",
            "The client says the gateway is unreachable. It worked yesterday on the same network.",
            Network, TicketPriority.Urgent, 3),
        new("taylor", "Request access to the shared finance folder",
            "My manager approved this last week. I need read access to the Q4 planning folder.",
            Access, TicketPriority.Medium, 20),
        new("alex", "Monitor flickers when the laptop is docked",
            "It happens every few minutes and only with the docking station.",
            Hardware, TicketPriority.Low, 30),
        new("jamie", "Printer on the third floor prints blank pages",
            "Several people noticed it this morning. Toner was replaced on Monday.",
            Other, TicketPriority.Medium, 52),
        new("taylor", "Spreadsheet macro stopped working",
            "The monthly report macro fails with a type mismatch since Tuesday.",
            Software, TicketPriority.Medium, 70, Take(68, "sam"), Start(67, "sam")),
        new("alex", "New hire needs a laptop and accounts",
            "Starting on Monday. Standard developer setup, please.",
            Access, TicketPriority.High, 40, Take(38, "priya"), Start(37, "priya"),
            Say(36, "priya", "I reserved a laptop. Accounts will be ready on Friday.")),
        new("jamie", "Video calls drop every ten minutes",
            "Both Teams and Meet. The wired connection is stable for everything else.",
            Network, TicketPriority.High, 28, Take(26, "sam"), Start(25, "sam"),
            Say(24, "sam", "I checked the access point logs and saw roaming events at those times.")),
        new("taylor", "Installer for the design tool fails halfway",
            "Error 1603 near the end of the installation.",
            Software, TicketPriority.Low, 90, Take(88, "priya"), Start(87, "priya")),
        new("alex", "Password manager does not autofill in the browser",
            "The extension is installed but never offers my saved logins.",
            Software, TicketPriority.Medium, 46, Take(44, "sam"), Start(43, "sam"),
            Ask(42, "sam", "Which browser and version are you using? A screenshot of the extension settings would help.")),
        new("jamie", "Shared mailbox does not show new messages",
            "The support mailbox has been quiet since this morning, but customers say they wrote.",
            Access, TicketPriority.Urgent, 22, Take(21, "priya"), Start(20, "priya"),
            Ask(19, "priya", "Can you confirm the address customers are writing to?"),
            Say(5, "jamie", "It is help@example.com. Nothing arrived since 9:00."),
            Say(4, "priya", "Thanks. I found the rule that moved the messages and I am fixing it.")),
        new("taylor", "Keyboard keys are sticking",
            "Several keys on my laptop stay pressed after typing.",
            Hardware, TicketPriority.Low, 60, Take(58, "sam"), Start(57, "sam"),
            Ask(56, "sam", "Can you bring the laptop to the help desk tomorrow morning?")),
        new("alex", "Cannot reach the staging server over SSH",
            "Connection times out. My key worked last week.",
            Network, TicketPriority.High, 120, Take(118, "sam"), Start(117, "sam"),
            Resolve(110, "sam", "The firewall rule for your address had expired. It is renewed and SSH works again.")),
        new("jamie", "Reset my multi-factor authentication",
            "I replaced my phone and lost the authenticator codes.",
            Access, TicketPriority.Urgent, 100, Take(99, "priya"), Start(98, "priya"),
            Resolve(96, "priya", "Verified your identity with your manager and enrolled the new phone.")),
        new("taylor", "Slow performance opening large spreadsheets",
            "Files over 20 MB take several minutes to open.",
            Software, TicketPriority.Medium, 150, Take(148, "priya"), Start(147, "priya"),
            Resolve(140, "priya", "Moved the files to local sync and disabled the legacy add-in that slowed loading.")),
        new("alex", "Wi-Fi unavailable in meeting room B",
            "No networks are visible in the room since the move.",
            Network, TicketPriority.Medium, 200, Take(198, "sam"), Start(197, "sam"),
            Resolve(190, "sam", "The access point was unplugged during the move. It is back online."), Close(185, "alex")),
        new("jamie", "Replace broken headset",
            "The left speaker stopped working.",
            Hardware, TicketPriority.Low, 300, Take(298, "priya"), Start(297, "priya"),
            Resolve(290, "priya", "Delivered a new headset to your desk."), Close(280, "jamie")),
        new("taylor", "Access to the analytics dashboard",
            "I need viewer access for the sales dashboard.",
            Access, TicketPriority.Medium, 400, Take(398, "sam"), Start(397, "sam"),
            Resolve(390, "sam", "Added you to the viewers group."), Close(380, "taylor")),
        new("alex", "Software license for the diagramming tool",
            "Our team trial expired and we need three seats.",
            Software, TicketPriority.Medium, 500, Take(498, "priya"), Start(497, "priya"),
            Resolve(490, "priya", "Three seats assigned from the existing contract."), Close(480, "alex")),
        new("jamie", "Conference room display shows no signal",
            "The HDMI input does not detect laptops.",
            Hardware, TicketPriority.High, 8, Take(7, "sam"), Start(6.5, "sam"),
            Resolve(2, "sam", "Replaced the faulty cable behind the panel. Please test it and close the ticket.")),
        new("taylor", "Outlook keeps asking for my password",
            "The prompt returns every few minutes since the password change.",
            Access, TicketPriority.Medium, 70, Take(69, "priya"), Start(68, "priya"),
            Resolve(30, "priya", "Cleared the cached credentials and signed you in again.")),
        new("alex", "Duplicate of an existing VPN request",
            "I opened this twice by mistake.",
            Network, TicketPriority.Low, 160),
        new("jamie", "Docking station with a loose USB-C port",
            "The cable disconnects when I touch the desk.",
            Hardware, TicketPriority.Medium, 12),
        new("taylor", "Unknown pop-up asking to install an extension",
            "It appears on every site since this morning. I did not click it.",
            Software, TicketPriority.Urgent, 1.5),
    ];

    public static async Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        IPasswordReader passwords,
        Func<string, string?> environment,
        TimeProvider clock,
        TextWriter output)
    {
        if (args is not ["demo", "seed"])
        {
            output.WriteLine($"Usage: demo seed\nThe password for the demo accounts comes from {PasswordVariable}, or is asked for interactively.");
            return 2;
        }

        var password = environment(PasswordVariable);
        if (string.IsNullOrEmpty(password))
        {
            password = passwords.Read("Password for the demo accounts: ");
            if (password is null)
            {
                output.WriteLine($"Set {PasswordVariable} or run this command in an interactive terminal.");
                return 2;
            }

            if (passwords.Read("Confirm password: ") != password)
            {
                output.WriteLine("The passwords do not match.");
                return 1;
            }
        }

        if (password.Length is < PasswordRules.MinimumLength or > PasswordRules.MaximumLength)
        {
            output.WriteLine($"The password must have {PasswordRules.MinimumLength} to {PasswordRules.MaximumLength} characters.");
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var accounts = provider.GetRequiredService<AccountService>();
        var database = provider.GetRequiredService<AppDbContext>();

        var actors = new Dictionary<string, Actor>();
        var createdAccounts = 0;
        foreach (var person in People)
        {
            var user = await users.FindByEmailAsync(person.Email);
            if (user is null)
            {
                var result = await accounts.CreateAsync(person.Email, person.Name, password, person.Role);
                if (!result.Succeeded)
                {
                    output.WriteLine($"Could not create {person.Email}: {string.Join(" ", result.Errors.Select(e => e.Description))}");
                    return 1;
                }

                user = (await users.FindByEmailAsync(person.Email))!;
                createdAccounts++;
            }

            // An existing account keeps the role it already has.
            var role = (await users.GetRolesAsync(user)).Single();
            actors[person.Key] = new Actor(user.Id, role);
        }

        var now = clock.GetUtcNow();
        var createdTickets = 0;
        foreach (var scenario in Scenarios)
        {
            var requester = actors[scenario.Requester];
            var exists = await database.Tickets.AnyAsync(t => t.RequesterId == requester.Id && t.Title == scenario.Title);
            if (exists)
            {
                continue;
            }

            Play(database, scenario, actors, now);
            await database.SaveChangesAsync();
            createdTickets++;
        }

        // Queued for the ingestion worker, which embeds them when it runs.
        var addedDocuments = await DemoDocuments.AddMissingAsync(
            database, provider.GetRequiredService<KbDocumentService>(), CancellationToken.None);

        output.WriteLine(
            $"Demo data ready: {createdAccounts} account(s), {createdTickets} ticket(s) and {addedDocuments} knowledge-base document(s) added.");
        return 0;
    }

    private static void Play(AppDbContext database, Scenario scenario, Dictionary<string, Actor> actors, DateTimeOffset now)
    {
        DateTimeOffset At(double hoursAgo) => now - TimeSpan.FromHours(hoursAgo);

        var requester = actors[scenario.Requester];
        var ticket = Ticket.Open(
            requester.Id, scenario.Title, scenario.Description, scenario.Category, scenario.Priority, At(scenario.HoursAgo));
        database.Tickets.Add(ticket);
        database.TicketHistory.Add(TicketHistoryEntry.Created(ticket, requester.Id));
        database.QueueEmbedding(ticket, now);

        foreach (var step in scenario.Steps)
        {
            var actor = actors[step.Who];
            var when = At(step.HoursAgo);

            switch (step.Kind)
            {
                case "take":
                    database.TicketHistory.Add(ticket.Assign(actor, actor, when));
                    break;
                case "start":
                    Change(TicketStatus.InProgress, null);
                    break;
                case "ask":
                    Comment();
                    Change(TicketStatus.WaitingForRequester, null);
                    break;
                case "say":
                    Comment();
                    break;
                case "resolve":
                    Change(TicketStatus.Resolved, step.Text);
                    break;
                case "close":
                    Change(TicketStatus.Closed, null);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown demo step '{step.Kind}'.");
            }

            void Change(TicketStatus to, string? text)
            {
                var change = ticket.ChangeStatus(actor, to, text, true, when);
                if (change.Comment is not null)
                {
                    database.TicketComments.Add(change.Comment);
                }

                database.TicketHistory.AddRange(change.History);
            }

            void Comment()
            {
                var (comment, reactivation) = ticket.AddComment(actor, step.Text!, when);
                database.TicketComments.Add(comment);
                if (reactivation is not null)
                {
                    database.TicketHistory.Add(reactivation);
                }
            }
        }
    }
}
