namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// Why a run failed. The codes are stable and part of the API. The messages are fixed here, so no text from
/// the AI service, which could hold a model's words, ends up in a run's error.
/// </summary>
public static class AiRunErrors
{
    // Decided by the API.
    public const string NotConfigured = "ai_not_configured";
    public const string Unavailable = "ai_unavailable";
    public const string Rejected = "ai_rejected";
    public const string InvalidAnswer = "ai_error";
    public const string Timeout = "timeout";
    public const string Interrupted = "interrupted";
    public const string Internal = "internal_error";

    private static readonly Dictionary<string, string> ApiMessages = new(StringComparer.Ordinal)
    {
        [NotConfigured] = "The AI service is not configured.",
        [Unavailable] = "The AI service could not be reached.",
        [Rejected] = "The AI service refused the API's service key.",
        [InvalidAnswer] = "The AI service answered with an error, or with an answer the API could not use.",
        [Timeout] = "The run did not finish within its time limit.",
        [Interrupted] = "The API stopped while the run was in progress.",
        [Internal] = "The API failed while running it. Its logs say why.",
    };

    /// <summary>Also decided by the API, when the person who asked is no longer support staff.</summary>
    public const string AccessDenied = "access_denied";

    // Reported by the AI service, in a run it answered as failed.
    private static readonly Dictionary<string, string> ServiceMessages = new(StringComparer.Ordinal)
    {
        ["ticket_not_found"] = "The ticket could not be read with the access of the person who started the run.",
        [AccessDenied] = "The API refused the run's access token.",
        ["api_unavailable"] = "The AI service could not reach the API.",
        ["api_error"] = "The API gave the AI service an answer it could not use.",
        ["model_unavailable"] = "The model could not be reached.",
        ["model_timeout"] = "The model did not answer in time.",
        ["model_rejected"] = "The model refused the request.",
        ["model_input_too_long"] = "The text was longer than the model can read at once.",
        ["knowledge_base_unavailable"] = "The AI service could not search the knowledge base.",
        ["agent_limit_reached"] = "The agent reached one of its limits before it proposed anything.",
        ["model_output_invalid"] = "The model's answer did not have the expected shape.",
    };

    /// <summary>The AI service also reports <c>timeout</c>: it is told the run's limit.</summary>
    public static bool IsReportedByService(string code) => code == Timeout || ServiceMessages.ContainsKey(code);

    /// <summary>Whether it is the code of a failed model call.</summary>
    public static bool IsModelError(string code) =>
        code.StartsWith("model_", StringComparison.Ordinal) && ServiceMessages.ContainsKey(code);

    public static string Describe(string code) =>
        ApiMessages.TryGetValue(code, out var message) ? message : ServiceMessages[code];
}
