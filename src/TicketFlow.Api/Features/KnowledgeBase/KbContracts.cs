using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Features.Tickets;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>A document to add, as a <c>multipart/form-data</c> form.</summary>
public sealed class UploadKbDocumentRequest
{
    /// <summary>Markdown (.md, .markdown), text (.txt) or PDF (.pdf), at most 5 MB.</summary>
    public IFormFile? File { get; init; }

    /// <summary>The file's name without its extension when left out.</summary>
    public string? Title { get; init; }

    /// <summary><c>Staff</c>, the default, or <c>Everyone</c> (AD-06).</summary>
    [EnumName(typeof(KbAudience))]
    public string? Audience { get; init; }
}

/// <summary>Which documents to list, newest first.</summary>
public sealed class KbDocumentListQuery
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    [FromQuery(Name = "status"), EnumName(typeof(KbDocumentStatus))]
    public string? Status { get; init; }

    [FromQuery(Name = "page"), Range(1, TicketListQuery.MaxPage)]
    public int Page { get; init; } = 1;

    [FromQuery(Name = "pageSize"), Range(1, MaxPageSize)]
    public int PageSize { get; init; } = DefaultPageSize;
}

public sealed record KbIngestionJobResponse(
    Guid Id,
    [property: JsonConverter(typeof(EnumNameConverter<IngestionJobKind>))] IngestionJobKind Kind,
    [property: JsonConverter(typeof(EnumNameConverter<IngestionJobStatus>))] IngestionJobStatus Status,
    int Attempts,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt);

/// <summary>The ticket that a document was made from. Support staff see every ticket.</summary>
public sealed record KbSourceTicketResponse(Guid Id, int Number);

/// <summary>A document, without its file or its chunks. <c>LatestJob</c> is its newest job.</summary>
public sealed record KbDocumentResponse(
    Guid Id,
    string Title,
    [property: JsonConverter(typeof(EnumNameConverter<KbAudience>))] KbAudience Audience,
    string FileName,
    string ContentType,
    int SizeBytes,
    [property: JsonConverter(typeof(EnumNameConverter<KbDocumentStatus>))] KbDocumentStatus Status,
    string? Error,
    DateTimeOffset CreatedAt,
    int ChunkCount,
    KbIngestionJobResponse? LatestJob,
    KbSourceTicketResponse? SourceTicket);

public sealed record KbDocumentPageResponse(
    IReadOnlyList<KbDocumentResponse> Items, int Page, int PageSize, int TotalCount);

/// <summary>A chunk as citations show it: its text, heading path, page and place in the document (AD-10).</summary>
public sealed record KbChunkResponse(
    int Ordinal, string? Heading, int? Page, int StartOffset, int EndOffset, string Model, string Text);

/// <summary>A document with its latest jobs, newest first, and its chunks, in order.</summary>
public sealed record KbDocumentDetailResponse(
    KbDocumentResponse Document,
    IReadOnlyList<KbIngestionJobResponse> Jobs,
    IReadOnlyList<KbChunkResponse> Chunks);
