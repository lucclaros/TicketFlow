using System.Text.Json;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// The result of a triage run (P5.2): what the agent says about its work. What it proposes is stored apart
/// (<see cref="ActionProposal"/>). An agent that reached a limit has no summary, and <c>stopped</c> says which.
/// </summary>
internal sealed record AiTriage(
    string? Summary, string? Stopped, bool? ReadStaffDocuments, bool? ReadOtherTickets, JsonElement[]? Sources)
{
    public const int SummaryMaxLength = 2000;

    private static readonly string[] Limits =
        ["model_calls", "tool_calls", "failed_calls", "tokens", "time", "context"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static bool IsValid(JsonElement value)
    {
        AiTriage? triage;
        try
        {
            triage = value.Deserialize<AiTriage>(Json);
        }
        catch (JsonException)
        {
            return false;
        }

        return triage is { ReadStaffDocuments: not null, ReadOtherTickets: not null, Sources.Length: <= AiRunOutcome.MaxSources }
            && triage.Sources.All(AiRunOutcome.IsSource)
            && value.TryGetProperty("summary", out _) && value.TryGetProperty("stopped", out _)
            && (triage.Stopped is null
                ? !string.IsNullOrWhiteSpace(triage.Summary) && triage.Summary.Length <= SummaryMaxLength
                : triage.Summary is null && Limits.Contains(triage.Stopped));
    }
}
