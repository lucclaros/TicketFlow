using System.Text.Json;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// How a run ended, checked before it is stored: the AI service's answer must fit the tables, and must not
/// carry a credential the API gave it.
/// </summary>
internal sealed record AiRunOutcome(
    AiRunStatus Status,
    string? ErrorCode,
    string? Result,
    IReadOnlyList<AiServiceStep> Steps,
    IReadOnlyList<AiServiceLlmCall> LlmCalls)
{
    /// <summary>The version of the ticket that the proposals are about. Null without proposals.</summary>
    public uint? TicketVersion { get; init; }

    public IReadOnlyList<CheckedProposal> Proposals { get; init; } = [];

    public const int MaxSteps = 100;
    public const int MaxLlmCalls = 100;
    public const int MaxResultLength = 64 * 1024;
    public const int AnswerMaxLength = 4000;
    public const int MaxSources = 20;

    public string? Error => ErrorCode is null ? null : AiRunErrors.Describe(ErrorCode);

    public static AiRunOutcome Failed(string code) => new(AiRunStatus.Failed, code, null, [], []);

    /// <summary>Reads the AI service's answer. An answer the API cannot use throws, with <c>ai_error</c>.</summary>
    /// <param name="categories">Those the run could choose from.</param>
    public static AiRunOutcome From(
        AiRunKind kind,
        AiServiceRunAnswer answer,
        IReadOnlyCollection<string> categories,
        IReadOnlyCollection<string> secrets)
    {
        var steps = answer.Steps ?? throw Invalid("The answer has no steps.");
        var calls = answer.LlmCalls ?? throw Invalid("The answer has no model calls.");

        if (steps.Length > MaxSteps || calls.Length > MaxLlmCalls)
        {
            throw Invalid("The answer has too many steps or model calls.");
        }

        foreach (var step in steps)
        {
            if (step is null || step.Kind is not ("deterministic" or "model")
                || !Fits(step.Name, AiRunStep.NameMaxLength) || step.Summary is null
                || step.Summary.Length > AiRunStep.SummaryMaxLength
                || !double.IsFinite(step.DurationMs) || step.DurationMs < 0)
            {
                throw Invalid("A step of the answer does not fit the trace.");
            }
        }

        foreach (var call in calls)
        {
            if (call is null || !Fits(call.Provider, LlmCall.ProviderMaxLength)
                || !Fits(call.Model, LlmCall.ModelMaxLength) || !Fits(call.Purpose, LlmCall.PurposeMaxLength)
                || call.InputTokens < 0 || call.OutputTokens < 0 || call.Attempts < 1
                || !double.IsFinite(call.LatencyMs) || call.LatencyMs < 0
                || call.Cost < 0 || call.Cost >= 1_000_000
                || (call.Error is not null && !AiRunErrors.IsModelError(call.Error)))
            {
                throw Invalid("A model call of the answer does not fit the usage records.");
            }
        }

        if (answer.Proposals is { Length: > 0 } proposals
            && (answer.Status != "succeeded" || kind != AiRunKind.Triage || answer.TicketVersion is null
                || proposals.Length > ProposalIntake.MaxProposals))
        {
            throw Invalid("The answer has proposals that do not go with its run.");
        }

        var outcome = answer.Status switch
        {
            "succeeded" when answer.ErrorCode is null => new AiRunOutcome(
                AiRunStatus.Succeeded, null, CheckedResult(kind, answer.Result, categories), steps, calls),
            "failed" when answer.ErrorCode is { } code && AiRunErrors.IsReportedByService(code)
                && answer.Result is null or { ValueKind: JsonValueKind.Null } =>
                new AiRunOutcome(AiRunStatus.Failed, code, null, steps, calls),
            _ => throw Invalid("The answer's status, error code and result do not go together."),
        };

        // The AI service never needs to repeat a credential, so one in its answer is a bug there.
        if (secrets.Any(secret => secret.Length > 0 && Mentions(answer, secret)))
        {
            throw Invalid("The answer contains a credential that the API sent.");
        }

        return outcome;
    }

    private static string CheckedResult(
        AiRunKind kind, JsonElement? result, IReadOnlyCollection<string> categories)
    {
        if (result is not { ValueKind: JsonValueKind.Object } value)
        {
            throw Invalid("A successful run needs a result object.");
        }

        var valid = kind switch
        {
            AiRunKind.Analyze => AiAnalysis.IsValid(value, categories),
            AiRunKind.Answer => IsAnswer(value),
            AiRunKind.Triage => AiTriage.IsValid(value),
            _ => false,
        };

        var text = value.GetRawText();
        if (!valid || text.Length > MaxResultLength)
        {
            throw Invalid($"The result does not have the shape of a {kind} run's.");
        }

        return text;
    }

    /// <summary>The documents the result cites.</summary>
    public IReadOnlyList<Guid> CitedDocuments()
    {
        if (Result is null)
        {
            return [];
        }

        using var result = JsonDocument.Parse(Result);
        return [.. result.RootElement.GetProperty("sources").EnumerateArray()
            .Select(source => source.GetProperty("documentId").GetGuid()).Distinct()];
    }

    /// <summary>An answer with its sources, or an abstention with its reason and nothing else.</summary>
    private static bool IsAnswer(JsonElement value)
    {
        if (!value.TryGetProperty("answerable", out var answerable)
            || !value.TryGetProperty("reason", out var reason)
            || !value.TryGetProperty("answer", out var answer)
            || !value.TryGetProperty("sources", out var sources)
            || sources.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        return answerable.ValueKind switch
        {
            JsonValueKind.True => reason.ValueKind == JsonValueKind.Null
                && answer.ValueKind == JsonValueKind.String && Fits(answer.GetString(), AnswerMaxLength)
                && sources.GetArrayLength() is >= 1 and <= MaxSources
                && sources.EnumerateArray().All(IsSource),
            JsonValueKind.False => reason.ValueKind == JsonValueKind.String
                && reason.GetString() is "no_sources" or "not_in_sources" or "invalid_answer"
                && answer.ValueKind == JsonValueKind.Null
                && sources.GetArrayLength() == 0,
            _ => false,
        };
    }

    internal static bool IsSource(JsonElement source) =>
        source.ValueKind == JsonValueKind.Object
        && IsId(source, "chunkId") && IsId(source, "documentId")
        && source.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String
        && source.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
        && source.TryGetProperty("heading", out var heading)
        && heading.ValueKind is JsonValueKind.String or JsonValueKind.Null
        && source.TryGetProperty("page", out var page)
        && page.ValueKind is JsonValueKind.Number or JsonValueKind.Null;

    private static bool IsId(JsonElement source, string name) =>
        source.TryGetProperty(name, out var id) && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out _);

    private static bool Fits(string? text, int maxLength) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= maxLength;

    private static AiServiceException Invalid(string message) => new(AiRunErrors.InvalidAnswer, message);

    /// <summary>Whether the secret is in any text of the answer, JSON escapes decoded.</summary>
    private static bool Mentions(AiServiceRunAnswer answer, string secret)
    {
        bool In(string? text) => text?.Contains(secret, StringComparison.Ordinal) == true;

        bool InJson(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.String => In(element.GetString()),
            JsonValueKind.Object => element.EnumerateObject().Any(property => In(property.Name) || InJson(property.Value)),
            JsonValueKind.Array => element.EnumerateArray().Any(InJson),
            _ => false,
        };

        return (answer.Result is { } result && InJson(result))
            || answer.Steps!.Any(step => In(step.Name) || In(step.Summary))
            || answer.LlmCalls!.Any(call => In(call.Provider) || In(call.Model) || In(call.Purpose))
            || (answer.Proposals ?? []).Any(proposal => proposal is not null
                && (In(proposal.Rationale) || (proposal.Payload is { } payload && InJson(payload))));
    }
}
