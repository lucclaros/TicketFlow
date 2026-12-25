using System.Text.RegularExpressions;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.GitHubIssues;

/// <summary>
/// The text of an issue, as it will be sent. It is made when the proposal is stored, so the approver reads exactly
/// what GitHub gets.
/// </summary>
public static partial class GitHubIssueText
{
    /// <summary>GitHub's limit.</summary>
    public const int TitleMaxLength = 256;

    public const int BodyMaxLength = 8000;

    /// <summary>What the model may write, before the redaction and the end of the body.</summary>
    public const int ModelTitleMaxLength = 200;

    public const int ModelBodyMaxLength = 4000;

    /// <summary>
    /// A line that is invisible on GitHub. An issue with it is this ticket's (R-001-12). The random value is on GitHub
    /// only once the issue is, so nobody else can have written it before.
    /// </summary>
    public static string Marker(Guid ticketId, Guid markerId) =>
        $"<!-- ticketflow ticket={ticketId:D} issue={markerId:D} -->";

    /// <summary>The title and the body without personal data or secrets, or null when they do not fit.</summary>
    public static (string Title, string Body)? Compose(
        Guid ticketId,
        long ticketNumber,
        Guid markerId,
        string title,
        string body,
        IReadOnlyCollection<RedactedPerson> people)
    {
        var cleanTitle = Clean(title.ReplaceLineEndings(" "), people);
        var cleanBody = Clean(body.ReplaceLineEndings("\n"), people);
        var whole = $"{cleanBody}\n\n---\nSent from ticket {ticketNumber} of TicketFlow.\n\n{Marker(ticketId, markerId)}";
        return cleanTitle.Length is > 0 and <= TitleMaxLength && whole.Length <= BodyMaxLength
            ? (cleanTitle, whole)
            : null;
    }

    private static string Clean(string text, IReadOnlyCollection<RedactedPerson> people)
    {
        var result = Redactor.Redact(text, people).Text;
        // A comment is invisible on GitHub, and could copy the marker of another ticket.
        result = result.Replace("<!--", "<! --", StringComparison.Ordinal);
        // Markdown would turn &commat;name into @name, after everything below.
        result = CharacterReference().Replace(result, "& ");
        // On GitHub, @name notifies whoever has that name, and #7 and GH-7 link to the repository's own issue 7.
        result = Mention().Replace(result, "(at)");
        result = IssueReference().Replace(result, "no. ");
        return ShortIssueReference().Replace(result, "GH ").Trim();
    }

    [GeneratedRegex(@"(?<![A-Za-z0-9])@(?=[A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Mention();

    [GeneratedRegex(@"#(?=[0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex IssueReference();

    /// <summary>Also with the backslash that Markdown removes.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9])GH\\?-(?=[0-9])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ShortIssueReference();

    [GeneratedRegex(@"&(?=#?[A-Za-z0-9]+;)", RegexOptions.CultureInvariant)]
    private static partial Regex CharacterReference();
}
