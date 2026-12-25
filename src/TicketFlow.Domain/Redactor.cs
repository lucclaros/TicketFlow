using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace TicketFlow.Domain;

public enum RedactionKind
{
    Name,
    Email,
    Phone,
    Card,
    IpAddress,
    Password,
    Token,
}

/// <summary>Someone on the ticket, by the name to look for. <c>Email</c> finds a user name such as rita.gomez.</summary>
public sealed record RedactedPerson(string DisplayName, bool IsRequester, string? Email = null);

public sealed record RedactionFinding(RedactionKind Kind, string Text);

/// <summary>The text without what was found, and what it was. Never log the findings.</summary>
public sealed record Redaction(string Text, IReadOnlyList<RedactionFinding> Findings);

/// <summary>
/// Takes personal data and secrets out of a ticket's text (AD-06). It is code and not a model, so that the same text
/// always gives the same result. Redacting a redacted text changes nothing. It follows patterns in English and
/// Spanish and misses what has none, so a person reads the result: <c>RedactorTests</c> keeps the list of misses.
/// </summary>
public static partial class Redactor
{
    public const string Requester = "[requester]";
    public const string Agent = "[agent]";
    public const string Email = "[email]";
    public const string Phone = "[phone number]";
    public const string Card = "[card number]";
    public const string IpAddress = "[IP address]";
    public const string Password = "[password]";
    public const string Token = "[token]";

    private const int TimeoutMs = 2000;
    private const int MinNamePartLength = 3;

    /// <summary>Parts of a name that are ordinary words of a ticket when they stand alone.</summary>
    private static readonly HashSet<string> CommonNameParts = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin", "administrator", "agent", "requester", "support", "user", "help", "desk", "team",
        "administrador", "administradora", "agente", "soporte", "usuario", "usuaria", "equipo",
        "the", "and", "del", "los", "las", "san", "van", "von", "der",
    };

    public static Redaction Redact(string text, IEnumerable<RedactedPerson> people)
    {
        var findings = new List<RedactionFinding>();
        var result = text.Normalize(NormalizationForm.FormC);

        // Tokens and passwords first: they can hold what looks like an email or a number.
        Replace(PrivateKey(), RedactionKind.Token, Token);
        Replace(KnownToken(), RedactionKind.Token, Token);
        Replace(AuthorizationValue(), RedactionKind.Token, Token);
        Replace(UrlPassword(), RedactionKind.Password, Password);
        Replace(CommandPassword(), RedactionKind.Password, Password);
        Replace(LabeledToken(), RedactionKind.Token, Token);
        Replace(StatedToken(), RedactionKind.Token, Token);
        Replace(QuotedPassword(), RedactionKind.Password, Password);
        Replace(LabeledPassword(), RedactionKind.Password, Password);
        Replace(StatedPassword(), RedactionKind.Password, Password);
        Replace(PasswordBelow(), RedactionKind.Password, Password);
        Replace(OneTimeCode(), RedactionKind.Password, Password);
        Replace(LongToken(), RedactionKind.Token, Token, LooksRandom);
        Replace(EmailAddress(), RedactionKind.Email, Email);
        Replace(Ipv6(), RedactionKind.IpAddress, IpAddress, IdentifiesAMachine);
        Replace(Ipv4(), RedactionKind.IpAddress, IpAddress, IdentifiesAMachine);
        Replace(CardNumber(), RedactionKind.Card, Card, PassesTheCardCheck);
        Replace(LabeledPhone(), RedactionKind.Phone, Phone, value => !Date().IsMatch(value));
        Replace(Extension(), RedactionKind.Phone, Phone);
        Replace(PhoneNumber(), RedactionKind.Phone, Phone, LooksLikeAPhone);

        // Whole names of everybody before any part, so that a shared first name does not split another's full name.
        var everybody = people.ToArray();
        foreach (var person in everybody)
        {
            var name = Spaces().Replace(person.DisplayName.Normalize(NormalizationForm.FormC).Trim(), " ");
            if (name.Contains(' '))
            {
                Replace(Words(AnyAccent(name), RegexOptions.IgnoreCase), RedactionKind.Name, RoleOf(person));
            }

            if (person.Email?.Split('@')[0] is { Length: > MinNamePartLength } login && login.Any(c => !char.IsLetter(c)))
            {
                Replace(Words(Regex.Escape(login), RegexOptions.IgnoreCase), RedactionKind.Name, RoleOf(person));
            }
        }

        foreach (var person in everybody)
        {
            foreach (var part in NameParts(person.DisplayName))
            {
                // Only as a name is written: "Mark" and "MARK", not the verb.
                var forms = new[] { part, Capitalized(part), part.ToUpperInvariant() }.Distinct().Select(AnyAccent);
                Replace(Words($"(?:{string.Join('|', forms)})", RegexOptions.None), RedactionKind.Name, RoleOf(person));
            }
        }

        return new Redaction(result, findings);

        // A pattern's "value" group is what goes away. Without one, it is the whole match.
        void Replace(Regex pattern, RedactionKind kind, string placeholder, Func<string, bool>? accept = null) =>
            result = pattern.Replace(result, match =>
            {
                var value = match.Groups["value"] is { Success: true } group ? group : (Capture)match;
                if (accept?.Invoke(value.Value) == false)
                {
                    return match.Value;
                }

                findings.Add(new RedactionFinding(kind, value.Value));
                var start = value.Index - match.Index;
                return string.Concat(match.Value.AsSpan(0, start), placeholder, match.Value.AsSpan(start + value.Length));
            });
    }

    private static string RoleOf(RedactedPerson person) => person.IsRequester ? Requester : Agent;

    private static IEnumerable<string> NameParts(string displayName) =>
        displayName.Normalize(NormalizationForm.FormC)
            .Split([' ', '\t', '-', '.', ',', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(part => part.Length >= MinNamePartLength && !CommonNameParts.Contains(part) && part.All(IsNameCharacter));

    private static bool IsNameCharacter(char c) => char.IsLetter(c) || c is '\'' or '’';

    private static string Capitalized(string part) => char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant();

    private static Regex Words(string pattern, RegexOptions options) => new(
        $@"(?<![\p{{L}}\p{{N}}_]){pattern}(?![\p{{L}}\p{{N}}_])",
        options | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(TimeoutMs));

    /// <summary>A pattern for the name with or without its accents: people write José and Jose.</summary>
    private static string AnyAccent(string name)
    {
        var pattern = new StringBuilder();
        foreach (var c in name)
        {
            var upper = char.IsUpper(c);
            var variants = Plain(char.ToLowerInvariant(c)) switch
            {
                'a' => "aáàâäãå",
                'c' => "cç",
                'e' => "eéèêë",
                'i' => "iíìîï",
                'n' => "nñ",
                'o' => "oóòôöõ",
                'u' => "uúùûü",
                _ => null,
            };
            pattern.Append(variants is not null ? $"[{(upper ? variants.ToUpperInvariant() : variants)}]"
                : c == ' ' ? @"\s+"
                : Regex.Escape(c.ToString()));
        }

        return pattern.ToString();
    }

    private static char Plain(char c) => c.ToString().Normalize(NormalizationForm.FormD)[0];

    private static bool LooksRandom(string value) =>
        value.Any(char.IsAsciiDigit)
        && ((value.Any(char.IsAsciiLetterUpper) && value.Any(char.IsAsciiLetterLower)) || value.All(char.IsAsciiHexDigit));

    /// <summary>Not the addresses that every machine has, nor a network mask.</summary>
    private static bool IdentifiesAMachine(string value) =>
        IPAddress.TryParse(value, out var address)
        && !IPAddress.IsLoopback(address)
        && !address.Equals(IPAddress.Any)
        && !address.Equals(IPAddress.IPv6Any)
        && (address.AddressFamily == AddressFamily.InterNetworkV6 || address.GetAddressBytes()[0] != 255);

    /// <summary>The Luhn check, which nine of ten other long numbers fail.</summary>
    private static bool PassesTheCardCheck(string value)
    {
        var sum = 0;
        var doubled = false;
        foreach (var c in value.Where(char.IsAsciiDigit).Reverse())
        {
            var digit = (c - '0') * (doubled ? 2 : 1);
            sum += digit > 9 ? digit - 9 : digit;
            doubled = !doubled;
        }

        return sum % 10 == 0;
    }

    /// <summary>
    /// Without a word such as "phone" before it, a number has to be written as one: with a plus sign, an area code in
    /// parentheses, or three groups or more. Dates, versions, sizes and error codes stay.
    /// </summary>
    private static bool LooksLikeAPhone(string value)
    {
        var digits = value.Count(char.IsAsciiDigit);
        if (digits > 19 || Date().IsMatch(value))
        {
            return false;
        }

        if (value[0] is '+' or '(')
        {
            return digits >= 8;
        }

        var groups = value.Split([' ', '-', '.', '(', ')', '/'], StringSplitOptions.RemoveEmptyEntries);
        return digits >= 9 && groups.Length >= 3 && groups.All(group => group.Length >= 2);
    }

    // A block that was cut before its end goes too, up to the end of the text.
    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|\z)", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex PrivateKey();

    // TicketFlow, GitHub, GitLab, OpenAI and Anthropic, Slack, AWS, Google, and any JSON Web Token.
    [GeneratedRegex(
        @"(?<![A-Za-z0-9_])(?:tf[dp]_[\w-]{8,}|gh[pousr]_\w{16,}|github_pat_\w{16,}|glpat-[\w-]{16,}|sk-[\w-]{16,}|xox[a-z]-[\w-]{10,}|(?:AKIA|ASIA)[A-Z0-9]{16}|AIza[\w-]{30,}|eyJ[\w-]{8,}\.[\w-]{8,}(?:\.[\w-]*)?)",
        RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex KnownToken();

    [GeneratedRegex(@"\b(?:Bearer|Basic)\s+(?<value>[A-Za-z0-9+/_.~-]{12,}=*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex AuthorizationValue();

    [GeneratedRegex(@"\b[a-z][a-z0-9+.-]{1,20}://[^\s:/@\[]{0,100}:(?!\[password\])(?<value>[^\s/]{1,200})@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex UrlPassword();

    [GeneratedRegex(@"(?<![\w-])(?:-u|--user)[ =]{1,3}[""']?(?![0-9]+:[0-9]+(?!\S))[^\s:""']{1,100}:(?!\[)(?<value>[^\s""']{1,200})", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex CommandPassword();

    /// <summary>Not what a redaction wrote. Any other text in brackets can be a password.</summary>
    private const string NotReplaced =
        @"(?!\[(?:requester|agent|email|phone number|card number|IP address|password|token)\])";

    // Markdown or HTML around a label or a value: **Password:** `x`. These groups never give a character back, or the
    // marks themselves would be taken for the password, and the password would stay (R-023-1).
    private const string Mark = "[*_`~]|</?[a-z]{1,10}>";
    private const string MarksThatClose = "(?>(?:" + Mark + @"|[""'”»](?=[ \t]))*)";
    private const string ClosingMarks = @"(?>(?:" + Mark + @"|[""'])*)";
    private const string OpeningMarks = "(?>(?:" + Mark + @")*[""'“«]?(?:" + Mark + ")*)";
    private const string Separator = ClosingMarks + @"[ \t]{0,3}[:=：]" + MarksThatClose + @"[ \t]{0,3}";

    private const string TokenWord =
        @"(?<![\p{L}])(?:(?:access|refresh|auth|api)[ _-]?(?:token|key|secret)|token|client[ _-]?secret|secret(?:[ _-]?key)?|clave (?:de )?api|secreto)";

    [GeneratedRegex(TokenWord + Separator + OpeningMarks + NotReplaced + @"(?<value>[^\s""'”,;&`]{4,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex LabeledToken();

    // Without a separator, only letters mixed with digits: "the token is abcd1234", not "the token is invalid".
    [GeneratedRegex(
        TokenWord + ClosingMarks + @"(?:[ \t]+(?:is|was|es|era|now|ahora)(?![\p{L}])|[ \t]{0,3}\|)?" + ClosingMarks + @"[ \t]{1,3}" + OpeningMarks
        + NotReplaced + @"(?!https?://)(?=[^\s]*[0-9])(?=[^\s]*[a-z])(?<value>[^\s""'”,;&`|]{7,}[^\s""'”,;&`|.:)])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex StatedToken();

    private const string PasswordWord = @"(?<![\p{L}])(?:passwords?|passcode|passphrase|passwd|pwd|pass|pin|contrase[ñn]as?|clave)";

    // Between the word and the password: "is", "was changed to", "nueva es", "temporal".
    private const string PasswordLink = ClosingMarks +
        @"(?:[ \t]+(?:is|was|are|now|to|as|be|changed|reset|set|new|temporary|es|era|fue|ahora|a|por|cambiada|nueva|temporal|provisoria|actual)(?![\p{L}])){0,4}";

    // The same, with other words between: "for the VPN is", "de la VPN es", "del correo:".
    private const string PasswordFiller = ClosingMarks + @"(?:[ \t]+[\p{L}\p{N}'’-]{1,20}){1,5}?(?:[ \t]+(?:is|was|to|es|era|fue|a|por)(?![\p{L}])|" + Separator + ")";

    /// <summary>Something that is no word, date or address: "Summer2024" and "4821", not "wrong".</summary>
    private const string NotAWord = NotReplaced +
        @"(?!https?://|[0-9]{1,4}[-/.][0-9]{1,2}[-/.][0-9])(?<value>(?:(?=[^\s]*[0-9])(?=[^\s]*[^\s0-9.,;:)*_`~|])[^\s`|]{3,}[^\s.,;:)`|]|[0-9]{4,}(?![^\s.,;:)*_`~|])))";

    // A phrase in quotes, backticks or bold.
    [GeneratedRegex(
        PasswordWord + PasswordLink + "(?:" + ClosingMarks + @"[ \t]+|" + Separator + ")"
        + @"(?:""" + NotReplaced + @"(?<value>[^""\r\n]{1,100})""|“" + NotReplaced + @"(?<value>[^”\r\n]{1,100})”|«" + NotReplaced + @"(?<value>[^»\r\n]{1,100})»|'" + NotReplaced
        + @"(?<value>[^'\r\n]{1,100})'|`" + NotReplaced + @"(?<value>[^`\r\n]{1,100})`|\*\*" + NotReplaced
        + @"(?<value>[^*\r\n]{1,100})\*\*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex QuotedPassword();

    // After a colon, any word, and those after it that have a digit: "Summer 2024!".
    [GeneratedRegex(
        PasswordWord + PasswordLink + Separator + OpeningMarks
        + NotReplaced + @"(?<value>[^\s""”»`]*[^\s""”»`.,;)'](?:[ \t]+(?=[^\s]*[0-9])[^\s""”»`]*[^\s""”»`.,;)']){0,3})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex LabeledPassword();

    // Also in the next cell of a table, or after a dash or an arrow.
    [GeneratedRegex(
        PasswordWord + "(?:(?:" + PasswordLink + "|" + PasswordFiller + ")" + ClosingMarks + @"[ \t]+|" + ClosingMarks
        + @"[ \t]{0,3}(?:\||(?:->|=>|→|[-–—])[ \t])[ \t]{0,20})" + OpeningMarks + NotAWord,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex StatedPassword();

    // On the next line, after a colon or when the label has a line of its own.
    [GeneratedRegex(
        "(?:" + PasswordWord + PasswordLink + Separator + @"|^[ \t#>*_`~-]*" + PasswordWord + PasswordLink + ClosingMarks + @"[ \t]*)"
        + @"(?:\r?\n[ \t>*-]*){1,2}" + OpeningMarks + NotAWord,
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex PasswordBelow();

    // Not any "code": error codes are what a solution needs.
    [GeneratedRegex(
        @"(?<![\p{L}])(?:(?:verification|security|one[ -]time|login|sign-in|2fa|mfa|sms|otp)[ -]code|otp|c[óo]digo (?:de )?(?:verificaci[óo]n|seguridad|acceso|sms))"
        + "(?:" + PasswordLink + @"[ \t]+|" + PasswordLink + Separator + ")" + OpeningMarks + @"(?<value>[0-9]{3}[ -][0-9]{3}|[0-9]{4,8})(?![0-9\p{L}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex OneTimeCode();

    [GeneratedRegex(@"(?<![\w/\\.+-])[A-Za-z0-9_+-]{32,}={0,2}(?![\w/\\])", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex LongToken();

    [GeneratedRegex(@"(?<![\p{L}\p{N}._%+-])[\p{L}\p{N}_%+][\p{L}\p{N}._%+'-]{0,63}@[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,62}\.)*[\p{L}\p{N}-]{0,62}[\p{L}\p{N}]", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex EmailAddress();

    [GeneratedRegex(@"(?<![\w:.])(?:[0-9a-f]{0,4}:){2,7}(?:(?:[0-9]{1,3}\.){3}[0-9]{1,3}|[0-9a-f]{1,4})?(?![\w:]|\.[0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex Ipv6();

    [GeneratedRegex(@"(?<![\w.])(?:(?:25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])(?![\w]|\.[0-9])", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"(?<![\w.,/-])[3-6][0-9]{3}(?:[ -]?[0-9]){9,15}(?![\w])", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex CardNumber();

    [GeneratedRegex(
        @"(?<![\p{L}])(?:phone|telephone|tel|cell|cellphone|mobile|whatsapp|fax|call(?:ed)?|ring|tel[ée]fono|m[óo]vil|celular|cel|fijo|ll[aá]m\p{L}{0,8})[.:]?(?:[ \t]+(?:number|no|me|us|him|her|them|at|on|is|n[úu]mero|nro|al|es))*[.:#]?[ \t]{0,3}(?<value>[+(]?[0-9](?:[ ().-]{0,3}[0-9]){5,18})(?![0-9\p{L}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex LabeledPhone();

    [GeneratedRegex(@"(?<![\p{L}])(?:ext|extension|extensi[óo]n|int)(?:\.|:|[ \t])[ \t#]{0,3}(?:number |n[úu]mero )?(?<value>[0-9]{3,6})(?![0-9\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex Extension();

    [GeneratedRegex(@"(?<![\p{L}\p{N}_.,:/\\#-])[+(]?[0-9](?:[ ().-]{0,3}[0-9]){6,24}(?![\p{L}\p{N}_])", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex PhoneNumber();

    [GeneratedRegex(@"^(?:[0-9]{4}[-./ ][0-9]{1,2}[-./ ][0-9]{1,2}|[0-9]{1,2}[-./][0-9]{1,2}[-./](?:19|20)[0-9]{2})(?![0-9])", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex Date();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex Spaces();
}
