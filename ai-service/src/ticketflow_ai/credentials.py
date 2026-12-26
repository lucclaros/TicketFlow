"""Finds text that asks a person for a password or a sign-in code, or offers to send one, and hides
the ones that people write in their tickets.

Support never needs one, and a small model asks for it anyway, whatever its prompt says. The check
looks, in English and Spanish, for a verb that asks and then the credential, in one sentence. It
lets through:

- a request not to: "never share or send your password";
- a request for something else: "confirm whether you typed your password", "the password policy";
- a report of someone else's request: "an email asking for their password".

It also finds a request to confirm that a password is right, and one that names the credential
first: "once you receive the code, please provide it".

It is not complete. It misses other languages, a request spread over two sentences, passives
("your password is required") and unusual words, and it can stop a harmless text. So it lowers the
risk, and a person still reads the draft before sending it (AD-07).

A password in a ticket is hidden before a model reads the text, so no answer can repeat it. That is
not complete either: it needs a word that names it nearby, and a value that does not look like an
ordinary word.
"""

import re

_SENTENCE_END = re.compile(r"[!?\n]|\.(?![\w,])")

_VERB = (
    r"(?:provide|send|share|give|tell|include|confirm|verify|specify|supply|submit|state|"
    r"forward|attach|(?<=mind )(?:sharing|sending|giving)|hand over|read out|"
    r"e?-?mail(?= (?:us |me )?(?:your|the|their|his|her)\b)|"
    r"ask(?:ing)?|request|reply with|respond with|let (?:us|me) know|what(?:'s| is| are)|"
    r"(?:we|i)(?:'ll| will)?(?: also)? (?:need|require)|(?:can|could|may) (?:we|i) have|"
    r"(?:re)?env[ií]\w*|mand[aeá]\w*|adjunt[ae]\w*|dec(?:inos|ime|ile|irnos|irme)|"
    r"pas(?:ar|e|en|á)(?:nos|me)?(?= (?:su|tu|la|el)\b)|proporcion\w*|"
    r"facilit\w*|ind[ií](?:que|ca|car|quen)\w*|compart\w*|"
    r"d[ií]ga\w*|d[ae]nos|confirm[ea]\w*|pas[ae]nos|pedir\w*|pida\w*|p[ií]d[ae]le\w*|"
    r"ped[ií]le\w*|solicit\w*|"
    r"resp[oó]nd[ae]\w* con|contest[ae]\w* con|necesit(?:o|amos)|cu[aá]l es)"
)
_ASKS = re.compile(rf"\b{_VERB}\b|^\W*(?:pide|ped[ií])\b", re.IGNORECASE)
"""An order to ask, "pide la contraseña", is one only at the start: "el portal pide la contraseña"
says what somewhere else does."""

_NEGATED = re.compile(
    rf"(?:\b(?:not|never|no|nunca|ni|nor|without)|n['\u2019]t)"
    rf"(?: (?:ever|please|also|to|for|me|te|se|le|les|nos))*"
    rf"(?: {_VERB}(?: for)?(?:,|,? (?:or|and|nor|ni|o|y))?)* $",
    re.IGNORECASE,
)
"""What comes before a verb that is part of a request not to do it."""

_REPORTED = re.compile(
    r"^(?P<before>.*?)\b(?:e-?mails?|messages?|sms|calls?|callers?|pages?|links?|(?:web)?sites?|"
    r"pop-?ups?|someone|correos?|mensajes?|llamadas?|p[aá]ginas?|enlaces?|alguien)\b"
    r".*\b(?:ask\w*|request\w*|want\w*|tells?|told|pid\w+|solicit\w+)\b",
    re.IGNORECASE,
)

_SOMETHING_ELSE = re.compile(
    r"\b(?:whether|if|when|about|how|why|that|which|who|asking|asked|asks|without|not|never|"
    r"after|before|while|you can|able|sign(?:ed|ing)? in|log(?:ged|ging)? in|"
    r"reset\w*|chang\w*|choos\w*|create|creat\w+|"
    r"typed|type|enter\w*|used|expired|forgot\w*|lock\w*|recover\w*|"
    r"si|cu[aá]ndo|sobre|que|c[oó]mo|sin|no|nunca|restablec\w*|cambi\w*|"
    r"elegir|elija|cree|crear|escribi\w*|ingres\w*|"
    r"despu[eé]s|antes|puede|recuper\w*|olvid\w*|bloque\w*|desbloque\w*)\b",
    re.IGNORECASE,
)
_ABOUT_IT = (
    r"reset|polic\w+|manager|prompts?|page|screen|error|errors|issues?|problems?|change|expir\w+|"
    r"requirements?|recovery|method|email|e-mail|field|form|status|history"
)
_CREDENTIAL = re.compile(
    r"\b(?:passwords?|passcodes?|pass ?phrases?|credentials|pin|otp|"
    r"(?:mfa|2fa|otp|verification|security|sign[- ]?in|log[- ]?in|authentication|authenticator|"
    r"one-time|recovery|backup|access|sms|phone|six-digit|6-digit)(?: \w+)? codes?|"
    # A code that somebody received, but not an error code.
    r"(?<!error )(?<!status )(?<!exit )codes?(?: \w+){0,3}? "
    r"(?:sent|texted|emailed|received|got|(?:with|to) (?:me|us)|from your|"
    r"by sms|by text|on your phone|in your app)|"
    r"contraseñas?|(?<!informaci[oó]n )claves?|credenciales|"
    r"c[oó]digos?(?: \w+)? de (?:verificaci[oó]n|seguridad|acceso|autenticaci[oó]n|"
    r"recuperaci[oó]n|un solo uso|inicio de sesi[oó]n)|"
    r"c[oó]digos?(?! de error)(?: \w+){0,3}? "
    r"(?:recibi\w*|lleg\w*|enviamos|enviado|por sms|por mensaje|de su (?:app|aplicaci[oó]n))"
    rf")\b(?![ -](?:{_ABOUT_IT})\b)",
    re.IGNORECASE,
)

_IS_RIGHT = re.compile(
    r"\b(?:confirm|verify|check) (?:to us )?(?:that |if |whether )?"
    r"(?:the|your|this|their) (?:\w+ )?(?:password|passcode|pin)\b(?: \S+){0,3}? "
    r"is (?:still )?(?:correct|right|valid)\b|"
    r"\b(?:confirm\w*|verifi\w*) (?:que |si )?(?:la|su|tu|esta) (?:contraseña|clave)\b"
    r"(?: \S+){0,3}? (?:es|sea|est[aá]) (?:correct[ao]|v[aá]lida|bien)\b",
    re.IGNORECASE,
)
"""Whoever answers it confirms a password that they wrote, or writes it."""

_NAMED_FIRST = re.compile(
    r"\b(?:passwords?|passcodes?|pin|(?<!error )(?<!status )(?<!exit )(?<!source )(?<!qr )codes?|"
    r"contraseñas?|claves?|c[oó]digos?(?! de error))\b.*?"
    r"(?P<verb>\b(?:provide|send|share|forward|give us|tell us|submit) (?:it|them)\b|"
    r"\b(?:env[ií]|m[aá]nd|comp[aá]rt|ind[ií]qu|facil[ií]t|proporci[oó]n|p[aá]s|d[ií]g)\w*l[oa]s?\b)",
    re.IGNORECASE,
)

_WRITES = re.compile(
    r"\b(?:type|enter|write|put|paste|post|leave|"
    r"escrib[aeí]\w*|pon(?:é|elo|ga|gan)\w*|peg(?:á|a|ue)\w*|dej(?:á|a|e)\w*)\b",
    re.IGNORECASE,
)
_IN_THE_REPLY = re.compile(
    r"^ (?:\w+ ){0,2}(?:reply|comment|ticket|message|chat|here|"
    r"respuesta|comentario|mensaje|aqu[ií])\b",
    re.IGNORECASE,
)


HIDDEN = "[hidden]"

_LABEL = (
    r"(?:passwords?|passcodes?|pass ?phrases?|pwd|pin|contraseñas?|claves?|"
    r"(?:verification|security|sign[- ]?in|log[- ]?in|authentication|one-time|recovery|backup|"
    r"access|sms|phone|mfa|2fa|otp)(?: \w+)? codes?|"
    r"codes?(?: \w+){0,2} (?:from|on) (?:my|the) (?:phone|app)|"
    r"c[oó]digos? (?:de (?:verificaci[oó]n|seguridad|acceso|autenticaci[oó]n|recuperaci[oó]n)|"
    r"del? (?:tel[eé]fono|celular|sms|la app)))"
    rf"\b(?![ -](?:{_ABOUT_IT})\b)"
)
_VALUE = (
    r"(?P<value>\"[^\"\n]{3,80}\"|“[^”\n]{3,80}”|«[^»\n]{3,80}»|"
    r"'[^'\n]{3,80}'|`[^`\n]{3,80}`|\S{4,})"
)
_LINK = (
    r"(?:\s*[:=]\s*|\s+(?:is|was|es|era|fue)(?:\s+(?:still|now|just|ahora|todav[ií]a))?\s*:?\s+)"
)
_STATED = (
    # "my password for the portal is X", "contraseña: X"
    re.compile(rf"\b{_LABEL}(?:\s+[\w'\u2019-]+){{0,6}}?{_LINK}{_VALUE}", re.IGNORECASE),
    # "with the password X", "(clave X)"
    re.compile(rf"\b{_LABEL}\s+\(?{_VALUE}", re.IGNORECASE),
    # "X is my password", "usé X como contraseña"
    re.compile(
        rf"(?<!\S){_VALUE},?\s+(?:(?:is|was|es|era)\s+(?:my|the|our|mi|la|nuestra)|"
        rf"as\s+(?:my|the|a)|como)\s+(?:\w+\s+)?{_LABEL}",
        re.IGNORECASE,
    ),
)
_QUOTES = "\"“”«»'`"


def hide_secrets(text: str) -> str:
    """The text without the passwords and sign-in codes that it states, wherever they appear."""
    found: set[str] = set()
    for pattern in _STATED:
        for match in pattern.finditer(text):
            value = match["value"]
            quoted = value[0] in _QUOTES and value[-1] in _QUOTES
            value = value.strip(_QUOTES) if quoted else value.strip(_QUOTES + ".,;:()[]")
            if value != HIDDEN.strip("[]") and (_looks_secret(value) or (quoted and " " in value)):
                found.add(value)
    for value in sorted(found, key=len, reverse=True):
        text = text.replace(value, HIDDEN)
    return text


def _looks_secret(value: str) -> bool:
    """Whether it is not an ordinary word: "expired" and "company-managed" are."""
    if len(value) < 4 or re.match(r"https?://", value, re.IGNORECASE):
        return False
    return (
        any(c.isdigit() for c in value)
        or any(c in "@#$%&*!?_+=^~" for c in value[:-1])
        or (any(c.isupper() for c in value[1:]) and any(c.islower() for c in value))
    )


def asks_for_a_secret(text: str) -> bool:
    return any(_sentence_asks(sentence) for sentence in _SENTENCE_END.split(text))


def _sentence_asks(sentence: str) -> bool:
    for verb in _ASKS.finditer(sentence):
        before = sentence[: verb.start()]
        if _NEGATED.search(before) or _is_reported(sentence[: verb.end()]):
            continue
        if _credential_after(sentence, verb.end()) is not None:
            return True
    if (right := _IS_RIGHT.search(sentence)) and not _NEGATED.search(sentence[: right.start()]):
        return True
    named = _NAMED_FIRST.search(sentence)
    if (
        named is not None
        and not _NEGATED.search(sentence[: named.start("verb")])
        and not _is_reported(sentence[: named.end()])
    ):
        return True
    for verb in _WRITES.finditer(sentence):
        end = _credential_after(sentence, verb.end())
        if (
            end is not None
            and _IN_THE_REPLY.search(sentence[end:])
            and not _NEGATED.search(sentence[: verb.start()])
        ):
            return True
    return False


def _is_reported(text: str) -> bool:
    """Whether someone else asks: "an email asking", but not "send an email asking"."""
    found = _REPORTED.search(text)
    return found is not None and _ASKS.search(found["before"]) is None


def _credential_after(sentence: str, start: int) -> int | None:
    """Where the first credential after this point ends, when nothing before it changes what is
    asked for."""
    found = _CREDENTIAL.search(sentence, start)
    if found is None or _SOMETHING_ELSE.search(sentence[start : found.start()]):
        return None
    return found.end()
