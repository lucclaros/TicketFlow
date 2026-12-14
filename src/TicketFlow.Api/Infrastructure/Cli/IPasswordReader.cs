namespace TicketFlow.Api.Infrastructure.Cli;

public interface IPasswordReader
{
    /// <summary>Asks for a password without showing it. Returns null when that is not possible.</summary>
    string? Read(string prompt);
}
