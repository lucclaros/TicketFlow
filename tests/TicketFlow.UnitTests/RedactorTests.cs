using TicketFlow.Domain;

namespace TicketFlow.UnitTests;

public sealed class RedactorTests
{
    private static readonly RedactedPerson[] People =
    [
        new("Rita Gómez", IsRequester: true, "rita.gomez@example.com"),
        new("Mark O'Neil", IsRequester: false, "mark@example.com"),
        new("Sam Agent", IsRequester: false, "sam.agent@example.com"),
    ];

    private static string Redact(string text) => Redactor.Redact(text, People).Text;

    [Theory]
    // Names, whole or in part, with or without accents.
    [InlineData("Rita Gómez cannot print.", "[requester] cannot print.")]
    [InlineData("rita gomez no puede imprimir", "[requester] no puede imprimir")]
    [InlineData("RITA GOMEZ", "[requester]")]
    [InlineData("Rita's laptop, says Gomez", "[requester]'s laptop, says [requester]")]
    [InlineData("Hola Rita, soy Mark O'Neil.", "Hola [requester], soy [agent].")]
    [InlineData("Ask Mark or MARK.", "Ask [agent] or [agent].")]
    [InlineData("Sam Agent fixed it. Thanks, Sam!", "[agent] fixed it. Thanks, [agent]!")]
    [InlineData("My user is rita.gomez and it is locked", "My user is [requester] and it is locked")]
    // Emails.
    [InlineData("Write to rita.gomez+vpn@mail.example.com.", "Write to [email].")]
    [InlineData("Escribime a josé@ejemplo.com.ar, gracias", "Escribime a [email], gracias")]
    [InlineData("<a.b@example.org>;c@example.org", "<[email]>;[email]")]
    // Phones.
    [InlineData("Call +54 9 11 4555-1234 today", "Call [phone number] today")]
    [InlineData("Call me at 555-0142 99", "Call me at [phone number]")]
    [InlineData("(011) 4555-1234", "[phone number]")]
    [InlineData("212-555-0142 or 212.555.0142", "[phone number] or [phone number]")]
    [InlineData("Mi celular es 1145551234.", "Mi celular es [phone number].")]
    [InlineData("Tel.: 4555-1234", "Tel.: [phone number]")]
    [InlineData("Llamame al 612 345 678", "Llamame al [phone number]")]
    [InlineData("Teléfono 4555 1234, ext. 204", "Teléfono [phone number], ext. [phone number]")]
    // IP addresses.
    [InlineData("The server 192.168.10.24 is down.", "The server [IP address] is down.")]
    [InlineData("http://10.0.0.5:8080/x", "http://[IP address]:8080/x")]
    [InlineData("ping fe80::1ff:fe23:4567:890a fails", "ping [IP address] fails")]
    [InlineData("2001:0db8:85a3:0000:0000:8a2e:0370:7334", "[IP address]")]
    // Passwords.
    [InlineData("Password: hunter", "Password: [password]")]
    [InlineData("password=Abc.123!", "password=[password]")]
    [InlineData("My password is Summer2024.", "My password is [password].")]
    [InlineData("The password was changed to Blue-Sky-7, try it", "The password was changed to [password], try it")]
    [InlineData("the new password is \"correct horse\"", "the new password is \"[password]\"")]
    [InlineData("La contraseña es Verano2024", "La contraseña es [password]")]
    [InlineData("contrasena nueva: verano", "contrasena nueva: [password]")]
    [InlineData("My password for the VPN is Summer2024", "My password for the VPN is [password]")]
    [InlineData("La contraseña del correo es Verano2024!", "La contraseña del correo es [password]")]
    [InlineData("password for the VPN: Summer2024", "password for the VPN: [password]")]
    [InlineData("Contraseña: verano", "Contraseña: [password]")]
    [InlineData("la clave es «caballo azul»", "la clave es «[password]»")]
    [InlineData("El PIN es 4821", "El PIN es [password]")]
    [InlineData("postgresql://app:s3cret@db.example.com/x", "postgresql://app:[password]@db.example.com/x")]
    // Markdown around the label, the separator or the value (R-023-1).
    [InlineData("**Password:** Summer2024", "**Password:** [password]")]
    [InlineData("**Password**: hunter", "**Password**: [password]")]
    [InlineData("__Contraseña:__ _verano_", "__Contraseña:__ _[password]")]
    [InlineData("`password`: `Summer2024`", "`password`: `[password]`")]
    [InlineData("Password: `correct horse`", "Password: `[password]`")]
    [InlineData("**Password:** **correct horse**", "**Password:** **[password]**")]
    [InlineData("**Password: Summer2024**", "**Password: [password]")]
    [InlineData("- *Clave* = ~~vieja~~", "- *Clave* = ~~[password]")]
    [InlineData("the **password** is **Summer2024**.", "the **password** is **[password]**.")]
    [InlineData("**API key:** `abcd1234`", "**API key:** `[token]`")]
    [InlineData("**Token**: **abcd1234**", "**Token**: **[token]")]
    [InlineData("<b>Password:</b> <code>Summer2024</code>", "<b>Password:</b> <code>[password]")]
    [InlineData("Password : [Summer2024]", "Password : [password]")]
    [InlineData("the password is \"[a] horse\"", "the password is \"[password]\"")]
    // Whole, and not only its first part (R-023-2).
    [InlineData("Password: Summer 2024!", "Password: [password]")]
    [InlineData("::ffff:10.0.0.5", "[IP address]")]
    [InlineData("https://user:p@ss:w@example.com/x", "https://user:[password]@example.com/x")]
    // On the next line, in a table and in a command.
    [InlineData("Password:\nSummer2024", "Password:\n[password]")]
    [InlineData("### Contraseña\n\nVerano2024\n", "### Contraseña\n\n[password]\n")]
    [InlineData("| Password | Summer2024 |", "| Password | [password] |")]
    [InlineData("password -> Summer2024", "password -> [password]")]
    [InlineData("curl -u rob:hunter https://example.com", "curl -u rob:[password] https://example.com")]
    // One-time codes and cards.
    [InlineData("The verification code is 482913", "The verification code is [password]")]
    [InlineData("código de verificación: 482 913", "código de verificación: [password]")]
    [InlineData("Card 4111111111111111, 4111 1111 1111 1111", "Card [card number], [card number]")]
    // Tokens.
    [InlineData("The token is abcd1234efgh.", "The token is [token].")]
    [InlineData("el token es abcd1234efgh", "el token es [token]")]
    [InlineData("Authorization: Bearer abcdefghijkl.mnop", "Authorization: Bearer [token]")]
    [InlineData("api_key=abcd1234efgh&x=1", "api_key=[token]&x=1")]
    [InlineData("{\"access_token\": \"zz-11-yy\"}", "{\"access_token\": \"[token]\"}")]
    [InlineData("Token: 9f8e7d6c", "Token: [token]")]
    [InlineData("clave de API: 9f8e7d6c", "clave de API: [token]")]
    [InlineData("0123456789abcdef0123456789abcdef", "[token]")]
    [InlineData("a 7Hq2mZx9Lw4Rt6Yb1Nc8Vd3Kf5Gj0PsA b", "a [token] b")]
    public void It_replaces_personal_data_and_secrets(string text, string expected)
    {
        var redaction = Redactor.Redact(text, People);

        Assert.Equal(expected, redaction.Text);
        Assert.Equal(text == expected, redaction.Findings.Count == 0);
        // The server redacts again what the person sends, so what it wrote itself must not count.
        Assert.Empty(Redactor.Redact(redaction.Text, People).Findings);
    }

    /// <summary>Every label, mark, separator and value together: nobody thinks of all of them one by one.</summary>
    [Fact]
    public void No_mark_or_separator_hides_a_secret()
    {
        string[] labels = ["Password", "contraseña", "PIN", "Token", "API key"];
        (string Open, string Close)[] marks = [("", ""), ("**", "**"), ("*", "*"), ("_", "_"), ("`", "`"), ("~~", "~~"), ("\"", "\""), ("<b>", "</b>")];
        string[] separators = [": ", ":", " : ", "=", " = ", ":  ", " is ", " es "];
        string[] values = ["Summer2024", "a1b2c3d4e5", "x_9-Y*z7!", "[Q7w8e9r0]"];
        var failures = new List<string>();

        foreach (var label in labels)
            foreach (var (open, close) in marks)
                foreach (var separator in separators)
                    foreach (var (before, after) in marks)
                        foreach (var value in values)
                        {
                            // The separator outside the label's marks, and inside them.
                            foreach (var text in new[]
                            {
                $"{open}{label}{close}{separator}{before}{value}{after}",
                $"{open}{label}{separator.TrimEnd()}{close} {before}{value}{after}",
            })
                            {
                                var redaction = Redactor.Redact($"Hi. {text}\nBye.", People);
                                if (redaction.Findings.Count != 1
                                    || redaction.Text.Contains(value.Trim('[', ']')[1..^1], StringComparison.Ordinal)
                                    || !redaction.Text.EndsWith("\nBye.", StringComparison.Ordinal)
                                    || Redactor.Redact(redaction.Text, People).Findings.Count > 0)
                                {
                                    failures.Add($"{text}  =>  {redaction.Text.ReplaceLineEndings(" ")}");
                                }
                            }
                        }

        Assert.True(failures.Count == 0, $"{failures.Count}:\n{string.Join('\n', failures.Where((_, i) => i % Math.Max(1, failures.Count / 40) == 0))}");
    }

    [Fact]
    public void Tokens_with_a_known_shape_need_no_label()
    {
        // Built here, so that no scanner takes this file for a leak.
        string[] tokens =
        [
            "tfp_" + new string('a', 43),
            "gh" + "p_" + new string('b', 36),
            "s" + "k-" + "ant-" + new string('c', 30),
            "AK" + "IA" + new string('D', 16),
            "ey" + "J" + new string('e', 20) + "." + new string('f', 20) + "." + new string('g', 20),
            "-----BEGIN " + "PRIVATE KEY-----\nabc\ndef\n-----END " + "PRIVATE KEY-----",
            // Cut before its end.
            "-----BEGIN RSA " + "PRIVATE KEY-----\nabc\ndef",
        ];

        Assert.All(tokens, token => Assert.Equal("See: [token]", Redact($"See: {token}")));
    }

    [Theory]
    [InlineData("Mark it as read? No: mark it as spam.", "[agent] it as read? No: mark it as spam.")]
    [InlineData("The agent asked support.", null)]
    [InlineData("Ritalin, Marker and Samuel", null)]
    [InlineData("On 2026-12-25 10:30:45 and 25/12/2026, 25-12-2026", null)]
    [InlineData("Windows 10.0.26200, version 1.24.3, build 26200.1234", null)]
    [InlineData("Error 0x80070005, event 4625, code 2147942405", null)]
    [InlineData("Ports 8000-8080, 1920x1080, 12 345 678 bytes, KB5034441", null)]
    [InlineData("127.0.0.1, ::1, 0.0.0.0 and 255.255.255.0", null)]
    [InlineData("My password is wrong. The password expired. Password reset", null)]
    [InlineData("I forgot my password\nKB5034441 did not help", null)]
    [InlineData("**Password:** \n\n## Resolution", null)]
    [InlineData("| User | Password | Host |\n|---|---|---|", null)]
    [InlineData("The token is invalid, error code 1603", null)]
    [InlineData("docker run -u 1000:1000 x; order 4111111111111112", null)]
    [InlineData("The password must have 12 characters", null)]
    [InlineData("The password is valid to 2026-12-25. Password reset steps: open https://example.com/r1", null)]
    [InlineData("La contraseña no funciona y la clave es incorrecta", null)]
    [InlineData("Use std::string, or C:\\Program Files\\App\\app.exe", null)]
    [InlineData("Send it to @support, id 0199b1a0-0000-7000-8000-000000000001", null)]
    [InlineData("The extension .docx, an ext4 disk, error interno 500", null)]
    public void It_keeps_what_a_solution_needs(string text, string? expected) =>
        Assert.Equal(expected ?? text, Redact(text));

    /// <summary>What it misses, written down. The page says so, and a person reads the text before it is stored.</summary>
    [Theory]
    [InlineData("gracias, rita")] // A first name without a capital letter: it could be a word, as mark is.
    [InlineData("Omar from sales has it too")] // Someone who is not on the ticket.
    [InlineData("Riti, as friends call me")] // A nickname.
    [InlineData("my password is hunter")] // A password that looks like a word, without quotes or a colon.
    [InlineData("I sign in with hunter2")] // A password that nothing announces.
    [InlineData("Password - hunter")] // The same, without a colon.
    [InlineData("| User | Password |\n|---|---|\n| rob | Summer2024 |")] // Under a table's header.
    [InlineData("The code is 482913")] // It could be an error code.
    [InlineData("rita at example dot com")]
    [InlineData("4555-1234")] // A short number that nothing announces: it could be a range.
    [InlineData("1145551234")] // The same for one without separators: it could be an error code.
    [InlineData("DNI 30.123.456, 742 Evergreen Terrace")] // Identity documents and addresses.
    [InlineData("LAPTOP-RG-0042, C:\\Users\\rgomez, 00:1A:2B:3C:4D:5E")] // Machines, user names and MAC addresses.
    public void It_misses_these(string text) => Assert.Equal(text, Redact(text));

    [Fact]
    public void It_ends_soon_on_a_long_hostile_text()
    {
        foreach (var piece in new[] { "a", "1", "1 ", "a.", "::", "password is ", "call me ", "a@", "password:", "**password** ", "token is ", "-u a:", "[", "password\n", "4111 ", "-----BEGIN PRIVATE KEY", "https://a:" })
        {
            var text = string.Concat(Enumerable.Repeat(piece, 20_000 / piece.Length));
            // Each pattern has a time limit, and fails when it passes.
            Redactor.Redact(text, People);
        }
    }

    [Fact]
    public void The_findings_say_what_was_found()
    {
        var findings = Redactor.Redact("Rita wrote from 10.1.2.3", People).Findings;

        Assert.Equal(
            [new(RedactionKind.IpAddress, "10.1.2.3"), new RedactionFinding(RedactionKind.Name, "Rita")], findings);
    }
}
