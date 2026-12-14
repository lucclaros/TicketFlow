using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using TicketFlow.Api.Features.Categories;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

/// <summary>Enums travel as their names. Numbers are rejected, so stored values never leak into the contract.</summary>
public sealed class EnumNameConverter<TEnum>() : JsonStringEnumConverter<TEnum>(namingPolicy: null, allowIntegerValues: false)
    where TEnum : struct, Enum;

/// <summary>Required text whose length is measured after removing surrounding whitespace.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class TicketTextAttribute(int maxLength) : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        TicketText.IsValid(TicketText.Normalize(value as string), maxLength);

    public override string FormatErrorMessage(string name) =>
        $"{name} must have between 1 and {maxLength} characters, not counting surrounding spaces.";
}

// Deliberately no requester, status, number or assignee: the server decides them.
public sealed record CreateTicketRequest(
    [TicketText(Ticket.TitleMaxLength)] string? Title,
    [TicketText(Ticket.DescriptionMaxLength)] string? Description,
    [Required] int? CategoryId,
    [Required, EnumDataType(typeof(TicketPriority))]
    [property: JsonConverter(typeof(EnumNameConverter<TicketPriority>))]
    TicketPriority? Priority);

public sealed record TicketSummaryResponse(
    Guid Id,
    int Number,
    string Title,
    [property: JsonConverter(typeof(EnumNameConverter<TicketStatus>))] TicketStatus Status,
    [property: JsonConverter(typeof(EnumNameConverter<TicketPriority>))] TicketPriority Priority,
    string CategoryName,
    string RequesterName,
    DateTimeOffset CreatedAt);

public sealed record TicketResponse(
    Guid Id,
    int Number,
    string Title,
    string Description,
    [property: JsonConverter(typeof(EnumNameConverter<TicketStatus>))] TicketStatus Status,
    [property: JsonConverter(typeof(EnumNameConverter<TicketPriority>))] TicketPriority Priority,
    CategoryResponse Category,
    string RequesterName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record TicketPageResponse(TicketSummaryResponse[] Items, int Page, int PageSize, int TotalCount);

public sealed record TicketHistoryResponse(
    Guid Id,
    [property: JsonConverter(typeof(EnumNameConverter<TicketEventType>))] TicketEventType EventType,
    string ActorName,
    string? OldValue,
    string? NewValue,
    DateTimeOffset OccurredAt);
