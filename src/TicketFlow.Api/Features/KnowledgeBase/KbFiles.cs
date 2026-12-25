using System.Text.Unicode;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>
/// The files the knowledge base takes (P2.3): Markdown, text and PDF. What a file is comes from its bytes, never
/// from the type the client sends: a PDF starts with its signature, and text is UTF-8 without NUL characters. The
/// extension tells Markdown from text, and has to agree with the bytes.
/// </summary>
public static class KbFiles
{
    public const string Markdown = "text/markdown";
    public const string PlainText = "text/plain";
    public const string Pdf = "application/pdf";

    public const string Accepted = "Only Markdown (.md, .markdown), text (.txt) and PDF (.pdf) files are accepted.";

    private static ReadOnlySpan<byte> PdfSignature => "%PDF-"u8;

    /// <summary>The file's content type, or why the file is refused.</summary>
    public static KbFileType Sniff(string fileName, ReadOnlySpan<byte> content)
    {
        var isPdf = content.StartsWith(PdfSignature);
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" when isPdf => KbFileType.Of(Pdf),
            ".pdf" => KbFileType.Refused("The file is named .pdf, but it is not a PDF."),
            ".md" or ".markdown" or ".txt" when isPdf => KbFileType.Refused("The file is a PDF: its name should end in .pdf."),
            ".md" or ".markdown" when IsText(content) => KbFileType.Of(Markdown),
            ".txt" when IsText(content) => KbFileType.Of(PlainText),
            ".md" or ".markdown" or ".txt" => KbFileType.Refused("The file is not UTF-8 text."),
            _ => KbFileType.Refused(Accepted),
        };
    }

    /// <summary>
    /// The name to keep: what follows the last slash or backslash, without surrounding spaces. Null when nothing is
    /// left, when it is longer than <see cref="KbDocument.FileNameMaxLength"/>, or when it has an
    /// unsafe character.
    /// </summary>
    public static string? Name(string? fileName)
    {
        if (fileName is null)
        {
            return null;
        }

        var name = fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..].Trim();
        return name.Length is 0 or > KbDocument.FileNameMaxLength || HasUnsafeCharacter(name) ? null : name;
    }

    /// <summary>
    /// Whether a title or a name has a control character, a line break or a character that changes the direction of
    /// the text around it. They would break the line that names a source, in a citation or in a prompt (R-009-2).
    /// </summary>
    public static bool HasUnsafeCharacter(string text) => text.Any(c =>
        char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'));

    private static bool IsText(ReadOnlySpan<byte> content) => Utf8.IsValid(content) && !content.Contains((byte)0);
}

/// <summary>What <see cref="KbFiles.Sniff"/> found: a content type, or why the file is refused.</summary>
public sealed record KbFileType(string? ContentType, string? Error)
{
    public static KbFileType Of(string contentType) => new(contentType, null);

    public static KbFileType Refused(string error) => new(null, error);
}
