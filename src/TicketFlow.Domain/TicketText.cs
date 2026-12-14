namespace TicketFlow.Domain;

/// <summary>The rules for free text, shared by the domain and request validation.</summary>
public static class TicketText
{
    public static string Normalize(string? value) => value?.Trim() ?? string.Empty;

    // PostgreSQL cannot store the null character.
    public static bool IsValid(string normalized, int maxLength) =>
        normalized.Length > 0 && normalized.Length <= maxLength && !normalized.Contains('\0');
}
