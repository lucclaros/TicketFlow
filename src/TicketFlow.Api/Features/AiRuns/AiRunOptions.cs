using System.ComponentModel.DataAnnotations;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// Where the AI service listens, and the key it expects (AD-02). Both come from configuration: user secrets
/// in development, environment variables in a container. Without them, starting a run answers 503 and the
/// health reports the AI as not configured.
/// </summary>
public sealed class AiServiceOptions
{
    public const string Section = "AiService";

    /// <summary>The AI service's own minimum, so a key it would refuse fails here, at startup.</summary>
    public const int MinServiceKeyLength = 32;

    public Uri? BaseUrl { get; set; }

    public string? ServiceKey { get; set; }

    public bool IsConfigured => BaseUrl is not null && !string.IsNullOrEmpty(ServiceKey);
}

/// <summary>How the dispatcher sends runs to the AI service (AD-11).</summary>
public sealed class AiRunOptions
{
    public const string Section = "AiRuns";

    /// <summary>Whether this process sends runs. Tests turn it off, except the ones about runs.</summary>
    public bool DispatcherEnabled { get; set; } = true;

    /// <summary>The model runs on one small GPU (D-015), so one run at a time by default.</summary>
    [Range(1, 8)]
    public int MaxConcurrentRuns { get; set; } = 1;

    /// <summary>From the moment the dispatcher takes the run to its outcome, the AI service's call included.</summary>
    [Range(1, 1800)]
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// A run's token expires this long after its time limit, so the token cannot outlive its run by more,
    /// even when revoking it fails.
    /// </summary>
    [Range(0, 600)]
    public int TokenMarginSeconds { get; set; } = 30;

    /// <summary>
    /// How often the dispatcher looks for queued runs when nothing wakes it: a run queued by another API
    /// process, or one left queued while the AI service was being configured.
    /// </summary>
    [Range(1, 300)]
    public int PollSeconds { get; set; } = 5;
}
