namespace TicketFlow.Domain;

/// <summary>A classification for tickets. Inactive categories stay on old tickets but cannot be chosen.</summary>
public sealed class Category
{
    public const int NameMaxLength = 60;

    public int Id { get; set; }

    public required string Name { get; set; }

    public bool IsActive { get; set; } = true;
}
