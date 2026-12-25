using System.Text.Json;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// The result of an analyze run (P4.1), as the AI service sends it and the run stores it. Everything in it is a
/// suggestion: nothing changes the ticket until a person does it (AD-07). The draft is null when the AI service
/// left it out, because it asked for a password or a code.
/// </summary>
internal sealed record AiAnalysis(
    string? Summary,
    string? Intent,
    string? Category,
    string? Priority,
    string?[]? MissingInformation,
    AiAnalysisEscalation? Escalation,
    AiAnalysisStep?[]? ResolutionSteps,
    string? DraftReply,
    bool? ReadStaffDocuments,
    bool? ReadOtherTickets,
    JsonElement[]? Sources)
{
    public const int TextMaxLength = 2000;
    public const int MaxItems = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Whether it has every field, with a category that was offered and citations of its own sources.</summary>
    public static bool IsValid(JsonElement value, IReadOnlyCollection<string> categories)
    {
        AiAnalysis? analysis;
        try
        {
            analysis = value.Deserialize<AiAnalysis>(Json);
        }
        catch (JsonException)
        {
            return false;
        }

        if (analysis is not
            {
                MissingInformation.Length: <= MaxItems,
                Escalation.Needed: not null,
                ResolutionSteps.Length: <= MaxItems,
                ReadStaffDocuments: not null,
                ReadOtherTickets: not null,
                Sources.Length: <= AiRunOutcome.MaxSources,
            })
        {
            return false;
        }

        if (!analysis.Sources.All(AiRunOutcome.IsSource))
        {
            return false;
        }

        var chunks = analysis.Sources.Select(source => source.GetProperty("chunkId").GetGuid()).ToHashSet();
        return Fits(analysis.Summary) && Fits(analysis.Intent)
            && value.TryGetProperty("draftReply", out _)
            && (analysis.DraftReply is null || Fits(analysis.DraftReply))
            && analysis.Category is { } category && categories.Contains(category)
            && Enum.GetNames<TicketPriority>().Contains(analysis.Priority)
            && analysis.MissingInformation.All(Fits)
            && (analysis.Escalation.Needed.Value ? Fits(analysis.Escalation.Reason) : analysis.Escalation.Reason is null)
            && analysis.ResolutionSteps.All(step =>
                step is { Citations: not null } && Fits(step.Text) && step.Citations.All(chunks.Contains));
    }

    private static bool Fits(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= TextMaxLength;
}

internal sealed record AiAnalysisEscalation(bool? Needed, string? Reason);

internal sealed record AiAnalysisStep(string? Text, Guid[]? Citations);
