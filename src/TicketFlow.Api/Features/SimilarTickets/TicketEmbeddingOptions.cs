using System.ComponentModel.DataAnnotations;

namespace TicketFlow.Api.Features.SimilarTickets;

public sealed class TicketEmbeddingOptions
{
    public const string Section = "TicketEmbeddings";

    /// <summary>Whether this process embeds the tickets that wait. Tests turn it off, except their own.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often it looks for tickets when nothing wakes it, such as those that a command queued.</summary>
    [Range(1, 300)]
    public int PollSeconds { get; set; } = 10;

    /// <summary>
    /// Less similar tickets are not shown. Provisional: T-034 calibrates it, as it does the knowledge base's.
    /// </summary>
    [Range(0.0, 1.0)]
    public double MinSimilarity { get; set; } = 0.75;
}
