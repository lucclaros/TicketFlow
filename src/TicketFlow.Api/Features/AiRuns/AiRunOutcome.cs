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
    public const int MaxSteps = 100;
    public const int MaxLlmCalls = 100;
    public const int MaxResultLength = 64 * 1024;
    public const int AnalyzeSummaryMaxLength = 2000;

    public string? Error => ErrorCode is null ? null : AiRunErrors.Describe(ErrorCode);

    public static AiRunOutcome Failed(string code) => new(AiRunStatus.Failed, code, null, [], []);

    /// <summary>Reads the AI service's answer. An answer the API cannot use throws, with <c>ai_error</c>.</summary>
    public static AiRunOutcome From(AiRunKind kind, AiServiceRunAnswer answer, IReadOnlyCollection<string> secrets)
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
                || call.Cost < 0 || call.Cost >= 1_000_000)
            {
                throw Invalid("A model call of the answer does not fit the usage records.");
            }
        }

        var outcome = answer.Status switch
        {
            "succeeded" when answer.ErrorCode is null => new AiRunOutcome(
                AiRunStatus.Succeeded, null, CheckedResult(kind, answer.Result), steps, calls),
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

    private static string CheckedResult(AiRunKind kind, JsonElement? result)
    {
        if (result is not { ValueKind: JsonValueKind.Object } value)
        {
            throw Invalid("A successful run needs a result object.");
        }

        var valid = kind switch
        {
            AiRunKind.Analyze => value.TryGetProperty("summary", out var summary)
                && summary.ValueKind == JsonValueKind.String
                && Fits(summary.GetString(), AnalyzeSummaryMaxLength),
            _ => false,
        };

        var text = value.GetRawText();
        if (!valid || text.Length > MaxResultLength)
        {
            throw Invalid($"The result does not have the shape of a {kind} run's.");
        }

        return text;
    }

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
            || answer.LlmCalls!.Any(call => In(call.Provider) || In(call.Model) || In(call.Purpose));
    }
}
