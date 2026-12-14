using System.Text;

namespace TicketFlow.Api.Infrastructure.Cli;

public sealed class ConsolePasswordReader : IPasswordReader
{
    public string? Read(string prompt)
    {
        // Without a real console the input could not be hidden, so it is refused.
        if (Console.IsInputRedirected)
        {
            return null;
        }

        Console.Write(prompt);
        var password = new StringBuilder();

        while (true)
        {
            var key = Console.ReadKey(intercept: true);

            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return password.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (password.Length > 0)
                {
                    password.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                password.Append(key.KeyChar);
            }
        }
    }
}
