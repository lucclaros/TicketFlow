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

public sealed record AssignTicketRequest(
    // Required, so that leaving it out is not read as "unassign".
    [property: JsonRequired] Guid? AssigneeId,
    [Required] uint? Version);

public sealed record ClassifyTicketRequest(
    [Required] int? CategoryId,
    [Required, EnumDataType(typeof(TicketPriority))]
    [property: JsonConverter(typeof(EnumNameConverter<TicketPriority>))]
    TicketPriority? Priority,
    [Required] uint? Version);

public sealed record ChangeStatusRequest(
    [Required, EnumDataType(typeof(TicketStatus))]
    [property: JsonConverter(typeof(EnumNameConverter<TicketStatus>))]
    TicketStatus? Status,
    // Required to resolve, to reopen and to close an open ticket; refused otherwise.
    string? Comment,
    [Required] uint? Version);

public sealed record CreateCommentRequest(
    [TicketText(TicketComment.BodyMaxLength)] string? Body,
    // The version of the ticket the user was reading when they wrote.
    [Required] uint? Version);

public sealed record CommentResponse(
    Guid Id,
    string AuthorName,
    // Whether the author is who opened the ticket, as opposed to someone from support.
    bool ByRequester,
    string Body,
    DateTimeOffset CreatedAt);

/// <summary>The new comment and the ticket as it is after it, with its new version.</summary>
public sealed record CommentCreatedResponse(CommentResponse Comment, TicketResponse Ticket);

// No version: a note changes nothing in the ticket, so there is nothing to conflict with.
public sealed record CreateInternalNoteRequest([TicketText(TicketInternalNote.BodyMaxLength)] string? Body);

public sealed record InternalNoteResponse(
    Guid Id,
    // Null for a note about what happened on GitHub.
    string? AuthorName,
    string Body,
    DateTimeOffset CreatedAt,
    // The AI run that wrote it, when the author approved its proposal. Absent otherwise.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AiRunId = null);

public sealed record TicketTransitionResponse(
    [property: JsonConverter(typeof(EnumNameConverter<TicketStatus>))] TicketStatus Status,
    bool RequiresComment);

/// <summary>What the signed-in user can do with a ticket as it is now.</summary>
public sealed record TicketActionsResponse(
    bool Take, bool Assign, bool Unassign, bool Classify, bool Comment, TicketTransitionResponse[] Transitions);

public sealed record TicketSummaryResponse(
    Guid Id,
    int Number,
    string Title,
    [property: JsonConverter(typeof(EnumNameConverter<TicketStatus>))] TicketStatus Status,
    [property: JsonConverter(typeof(EnumNameConverter<TicketPriority>))] TicketPriority Priority,
    string CategoryName,
    string RequesterName,
    string? AssigneeName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record TicketResponse(
    Guid Id,
    int Number,
    string Title,
    string Description,
    [property: JsonConverter(typeof(EnumNameConverter<TicketStatus>))] TicketStatus Status,
    [property: JsonConverter(typeof(EnumNameConverter<TicketPriority>))] TicketPriority Priority,
    CategoryResponse Category,
    string RequesterName,
    string? AssigneeName,
    // Only for support staff, who need it to reassign.
    Guid? AssigneeId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    // Sent back with every change, to detect that someone else changed the ticket in between.
    uint Version,
    TicketActionsResponse Actions);

public sealed record TicketPageResponse(TicketSummaryResponse[] Items, int Page, int PageSize, int TotalCount);

public sealed record TicketHistoryResponse(
    Guid Id,
    [property: JsonConverter(typeof(EnumNameConverter<TicketEventType>))] TicketEventType EventType,
    string ActorName,
    string? OldValue,
    string? NewValue,
    // The comment written with the change, also listed among the ticket's comments.
    Guid? CommentId,
    string? Comment,
    DateTimeOffset OccurredAt,
    // The AI run that suggested the change. For support staff only, and absent otherwise.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AiRunId);
