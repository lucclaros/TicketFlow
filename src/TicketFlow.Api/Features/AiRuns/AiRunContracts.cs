using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using TicketFlow.Api.Features.Tickets;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>A run on a ticket. Answer runs have no ticket: they start from <c>POST /api/kb/answers</c>.</summary>
public sealed record StartAiRunRequest(
    [Required, AllowedValues(AiRunKind.Analyze, AiRunKind.Triage)]
    [property: JsonConverter(typeof(EnumNameConverter<AiRunKind>))]
    AiRunKind? Kind);

public sealed record AiRunStartedResponse(
    Guid Id,
    [property: JsonConverter(typeof(EnumNameConverter<AiRunStatus>))] AiRunStatus Status);

public sealed record AiRunSummaryResponse(
    Guid Id,
    [property: JsonConverter(typeof(EnumNameConverter<AiRunKind>))] AiRunKind Kind,
    [property: JsonConverter(typeof(EnumNameConverter<AiRunStatus>))] AiRunStatus Status,
    string RequestedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? FinishedAt,
    string? ErrorCode,
    // An answer run has a question, and the others a ticket.
    Guid? TicketId,
    int? TicketNumber,
    string? Question);

public sealed record AiRunResponse(
    Guid Id,
    [property: JsonConverter(typeof(EnumNameConverter<AiRunKind>))] AiRunKind Kind,
    [property: JsonConverter(typeof(EnumNameConverter<AiRunStatus>))] AiRunStatus Status,
    Guid? TicketId,
    // Answer runs only.
    string? Question,
    string RequestedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    // A stable code and a fixed sentence, for failed runs only.
    string? ErrorCode,
    string? Error,
    // What a successful run produced. An analyze run's is an analysis (AiAnalysis);
    // an answer run's has answerable, reason, answer and sources; a triage run's is an AiTriage.
    JsonElement? Result,
    AiRunStepResponse[] Steps,
    LlmCallResponse[] LlmCalls,
    AiRunUsageResponse Usage,
    // What the run proposes to do, for a person to approve or reject.
    ActionProposalResponse[] Proposals);

public sealed record AiRunStepResponse(
    int Ordinal,
    // Deterministic steps are code; model steps are the model's decisions (AD-11).
    [property: JsonConverter(typeof(EnumNameConverter<AiRunStepKind>))] AiRunStepKind Kind,
    string Name,
    string Summary,
    double DurationMs);

public sealed record LlmCallResponse(
    int Ordinal,
    string Provider,
    string Model,
    string Purpose,
    int InputTokens,
    int OutputTokens,
    double LatencyMs,
    int Attempts,
    decimal Cost,
    // Why the call failed, with a run's codes. Null for one that answered.
    string? ErrorCode);

/// <summary>The run's model calls added up, the failed ones included. The cost is in US dollars.</summary>
public sealed record AiRunUsageResponse(
    int Calls, int FailedCalls, int InputTokens, int OutputTokens, decimal Cost);

public sealed record ActionProposalResponse(
    Guid Id,
    [property: JsonConverter(typeof(EnumNameConverter<ActionProposalKind>))] ActionProposalKind Kind,
    // Only the values of its kind are present.
    ActionProposalPayload Payload,
    string Rationale,
    [property: JsonConverter(typeof(EnumNameConverter<ActionProposalStatus>))] ActionProposalStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    string? DecidedByName,
    DateTimeOffset? DecidedAt);

/// <summary>The executed proposal and the ticket as it is after it.</summary>
public sealed record ProposalApprovedResponse(ActionProposalResponse Proposal, TicketResponse Ticket);
