using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

public enum TicketAssignment
{
    All,
    Mine,
    Unassigned,
}

public enum TicketSort
{
    Updated,
    Created,
    Priority,
    Number,
}

public enum SortDirection
{
    Desc,
    Asc,
}

public enum ResolutionWindow
{
    Last7Days,
}

/// <summary>Text that must be one of the names of an enum. Numbers are rejected.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class EnumNameAttribute(Type enumType) : ValidationAttribute
{
    public string[] Names { get; } = Enum.GetNames(enumType);

    public override bool IsValid(object? value) =>
        value is null || (value is string text && Names.Contains(text, StringComparer.OrdinalIgnoreCase));

    public override string FormatErrorMessage(string name) =>
        $"{name} must be one of: {string.Join(", ", Names)}.";
}

/// <summary>A search term, measured after removing surrounding whitespace.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class SearchTermAttribute(int maxLength) : ValidationAttribute
{
    public override bool IsValid(object? value)
    {
        var term = TicketText.Normalize(value as string);

        // PostgreSQL cannot compare text with the null character.
        return term.Length <= maxLength && !term.Contains('\0');
    }

    public override string FormatErrorMessage(string name) =>
        $"{name} must have at most {maxLength} characters.";
}

/// <summary>
/// What to list. Every filter narrows the tickets the user can already see, and all of them apply
/// together.
/// </summary>
public sealed class TicketListQuery
{
    public const int SearchMaxLength = 100;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = 1_000_000;

    /// <summary>Part of a title, or a ticket number with or without "#".</summary>
    [FromQuery(Name = "search"), SearchTerm(SearchMaxLength)]
    public string? Search { get; init; }

    [FromQuery(Name = "status"), EnumName(typeof(TicketStatus))]
    public string? Status { get; init; }

    [FromQuery(Name = "priority"), EnumName(typeof(TicketPriority))]
    public string? Priority { get; init; }

    [FromQuery(Name = "categoryId"), Range(1, int.MaxValue)]
    public int? CategoryId { get; init; }

    /// <summary>Mine means assigned to the signed-in user.</summary>
    [FromQuery(Name = "assignment"), EnumName(typeof(TicketAssignment))]
    public string? Assignment { get; init; }

    /// <summary>
    /// Only tickets whose resolution date is within the last seven days, counted back from now in UTC.
    /// </summary>
    [FromQuery(Name = "resolved"), EnumName(typeof(ResolutionWindow))]
    public string? Resolved { get; init; }

    [FromQuery(Name = "sort"), EnumName(typeof(TicketSort))]
    public string? Sort { get; init; }

    [FromQuery(Name = "direction"), EnumName(typeof(SortDirection))]
    public string? Direction { get; init; }

    [FromQuery(Name = "page"), Range(1, MaxPage)]
    public int Page { get; init; } = 1;

    [FromQuery(Name = "pageSize"), Range(1, MaxPageSize)]
    public int PageSize { get; init; } = DefaultPageSize;

    /// <param name="tickets">Already limited to what the user can see.</param>
    /// <param name="userId">The signed-in user, never a value sent by the client.</param>
    /// <param name="now">The server's clock, in UTC.</param>
    public IQueryable<Ticket> Filter(IQueryable<Ticket> tickets, Guid userId, DateTimeOffset now)
    {
        var term = TicketText.Normalize(Search);
        if (term.Length > 0)
        {
            // The term is text to find, not a LIKE pattern.
            var pattern = "%" + term.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
            var digits = term.StartsWith('#') ? term[1..] : term;

            tickets = int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? tickets.Where(t => t.Number == number || EF.Functions.ILike(t.Title, pattern, @"\"))
                : tickets.Where(t => EF.Functions.ILike(t.Title, pattern, @"\"));
        }

        if (Parse<TicketStatus>(Status) is { } status)
        {
            tickets = tickets.Where(t => t.Status == status);
        }

        if (Parse<TicketPriority>(Priority) is { } priority)
        {
            tickets = tickets.Where(t => t.Priority == priority);
        }

        if (CategoryId is { } categoryId)
        {
            tickets = tickets.Where(t => t.CategoryId == categoryId);
        }

        if (Parse<ResolutionWindow>(Resolved) is not null)
        {
            // Reopening clears the date and closing keeps it, so the status needs no condition.
            var since = now.AddDays(-7);
            tickets = tickets.Where(t => t.ResolvedAt >= since && t.ResolvedAt <= now);
        }

        return Parse<TicketAssignment>(Assignment) switch
        {
            TicketAssignment.Mine => tickets.Where(t => t.AssigneeId == userId),
            TicketAssignment.Unassigned => tickets.Where(t => t.AssigneeId == null),
            _ => tickets,
        };
    }

    /// <summary>The id breaks ties, so a ticket cannot appear on two pages.</summary>
    public IQueryable<Ticket> Order(IQueryable<Ticket> tickets)
    {
        var ascending = Parse<SortDirection>(Direction) == SortDirection.Asc;

        return (Parse<TicketSort>(Sort) ?? TicketSort.Updated) switch
        {
            TicketSort.Created => ascending
                ? tickets.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
                : tickets.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id),
            TicketSort.Priority => ascending
                ? tickets.OrderBy(t => t.Priority).ThenBy(t => t.Id)
                : tickets.OrderByDescending(t => t.Priority).ThenByDescending(t => t.Id),
            // Numbers are unique, so there are no ties to break.
            TicketSort.Number => ascending
                ? tickets.OrderBy(t => t.Number)
                : tickets.OrderByDescending(t => t.Number),
            _ => ascending
                ? tickets.OrderBy(t => t.UpdatedAt).ThenBy(t => t.Id)
                : tickets.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.Id),
        };
    }

    private static TEnum? Parse<TEnum>(string? name)
        where TEnum : struct, Enum =>
        name is null ? null : Enum.Parse<TEnum>(name, ignoreCase: true);
}
