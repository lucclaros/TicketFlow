using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.KnowledgeBase;

namespace TicketFlow.Api.Infrastructure.Cli;

/// <summary>
/// The synthetic knowledge-base documents of <c>demo seed</c>: Markdown files embedded in the assembly, on the topics
/// of the demo tickets. Their policies, names and numbers are fictitious, and each one says so in its title and its
/// first lines.
/// </summary>
public static class DemoDocuments
{
    public const string TitleSuffix = " (synthetic)";

    public sealed record Document(string FileName, string Title, KbAudience Audience)
    {
        public byte[] Read()
        {
            using var stream = typeof(DemoDocuments).Assembly.GetManifestResourceStream("DemoDocuments/" + FileName)
                ?? throw new InvalidOperationException($"The demo document {FileName} is not embedded.");
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }

    public static readonly IReadOnlyList<Document> All =
    [
        new("vpn-from-home.md", "Connecting to the VPN from home" + TitleSuffix, KbAudience.Everyone),
        new("multi-factor-authentication.md", "Multi-factor authentication" + TitleSuffix, KbAudience.Everyone),
        new("passwords-and-lockouts.md", "Passwords, lockouts and repeated sign-in prompts" + TitleSuffix, KbAudience.Everyone),
        new("printers.md", "Printing problems" + TitleSuffix, KbAudience.Everyone),
        new("access-requests.md", "Requesting access and software" + TitleSuffix, KbAudience.Everyone),
        new("meeting-rooms.md", "Meeting room displays and Wi-Fi" + TitleSuffix, KbAudience.Everyone),
        new("new-hire-setup.md", "New hire setup checklist" + TitleSuffix, KbAudience.Staff),
        new("security-incident-triage.md", "Triage of suspicious pop-ups and phishing" + TitleSuffix, KbAudience.Staff),
        new("priorities-and-escalation.md", "Ticket priorities and escalation" + TitleSuffix, KbAudience.Staff),
    ];

    /// <summary>
    /// Adds the documents that are missing, by title, and queues their ingestion. Returns how many it added.
    /// </summary>
    public static async Task<int> AddMissingAsync(
        AppDbContext database, KbDocumentService documents, CancellationToken cancellationToken)
    {
        var added = 0;
        foreach (var document in All)
        {
            if (await database.KbDocuments.AnyAsync(d => d.Title == document.Title, cancellationToken))
            {
                continue;
            }

            var content = document.Read();
            var type = KbFiles.Sniff(document.FileName, content);
            if (type.ContentType is null)
            {
                throw new InvalidOperationException($"The demo document {document.FileName} is refused: {type.Error}");
            }

            // A document with the same bytes under another title counts as present.
            var result = await documents.AddAsync(
                document.Title, document.Audience, document.FileName, type.ContentType, content, cancellationToken);
            if (result.Document is not null)
            {
                added++;
            }
        }

        return added;
    }
}
