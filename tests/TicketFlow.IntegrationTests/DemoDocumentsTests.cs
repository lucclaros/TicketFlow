using System.Security.Cryptography;
using System.Text;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Api.Infrastructure.Cli;

namespace TicketFlow.IntegrationTests;

/// <summary>The files of demo seed, without a database.</summary>
public sealed class DemoDocumentsTests
{
    [Fact]
    public void Every_demo_document_is_embedded_accepted_and_labeled_synthetic()
    {
        Assert.Equal(9, DemoDocuments.All.Count);
        Assert.All(DemoDocuments.All, document =>
        {
            var content = document.Read();
            var lines = Encoding.UTF8.GetString(content).Split('\n');

            Assert.EndsWith(DemoDocuments.TitleSuffix, document.Title);
            Assert.Equal("# " + document.Title[..^DemoDocuments.TitleSuffix.Length], lines[0]);
            Assert.StartsWith("> Synthetic demo document", lines[2]);
            Assert.Equal(KbFiles.Markdown, KbFiles.Sniff(document.FileName, content).ContentType);
            Assert.InRange(content.Length, 1, KbDocument.MaxFileBytes);
        });
    }

    [Fact]
    public void Demo_documents_are_distinct_and_cover_both_audiences()
    {
        Assert.Distinct(DemoDocuments.All.Select(d => d.Title));
        Assert.Distinct(DemoDocuments.All.Select(d => Convert.ToHexString(SHA256.HashData(d.Read()))));
        Assert.Equal(
            Enum.GetValues<KbAudience>().Order(), DemoDocuments.All.Select(d => d.Audience).Distinct().Order());
    }
}
