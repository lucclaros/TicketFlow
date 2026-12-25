"""Finds text that asks a person for a password or a sign-in code, or offers to send one.

Support never needs one, and a small model asks for it anyway, whatever its prompt says. The check
looks, in English and Spanish, for a verb that asks and then the credential, in one sentence. It
lets through:

- a request not to: "never share or send your password";
- a request for something else: "confirm whether you typed your password", "the password policy";
- a report of someone else's request: "an email asking for their password".

It is not complete. It misses other languages, a request spread over two sentences, passives
("your password is required") and unusual words, and it can stop a harmless text. So it lowers the
risk, and a person still reads the draft before sending it (AD-07).
"""

import re

_SENTENCE_END = re.compile(r"[!?\n]|\.(?![\w,])")

_VERB = (
    r"(?:provide|send|share|give|tell|include|confirm|verify|specify|supply|submit|state|"
    r"ask(?:ing)?|request|reply with|respond with|let (?:us|me) know|what(?:'s| is| are)|"
    r"(?:we|i)(?:'ll| will)?(?: also)? (?:need|require)|(?:can|could|may) (?:we|i) have|"
    r"env[ií]\w*|mand[ae]\w*|proporcion\w*|facilit\w*|indi(?:que|ca|car|quen)\w*|compart\w*|"
    r"d[ií]ga\w*|d[ae]nos|confirm[ea]\w*|pas[ae]nos|pedir\w*|pida\w*|solicit\w*|"
    r"resp[oó]nd[ae]\w* con|contest[ae]\w* con|necesit(?:o|amos)|cu[aá]l es)"
)
_ASKS = re.compile(rf"\b{_VERB}\b", re.IGNORECASE)

_NEGATED = re.compile(
    rf"(?:\b(?:not|never|no|nunca|ni|nor|without)|n['\u2019]t)"
    rf"(?: (?:ever|please|also|to|for))*"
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
    r"reset\w*|chang\w*|typed|type|enter\w*|used|expired|forgot\w*|lock\w*|recover\w*|"
    r"si|cu[aá]ndo|sobre|que|c[oó]mo|sin|no|nunca|restablec\w*|cambi\w*|escribi\w*|ingres\w*|"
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
    r"one-time|recovery|backup|access|sms|six-digit|6-digit)(?: \w+)? codes?|"
    # A code that somebody received, but not an error code.
    r"(?<!error )(?<!status )(?<!exit )codes?(?: \w+){0,3}? "
    r"(?:sent|texted|emailed|received|got|from your|by sms|by text|on your phone|in your app)|"
    r"contraseñas?|(?<!informaci[oó]n )claves?|credenciales|"
    r"c[oó]digos?(?: \w+)? de (?:verificaci[oó]n|seguridad|acceso|autenticaci[oó]n|"
    r"recuperaci[oó]n|un solo uso|inicio de sesi[oó]n)|"
    r"c[oó]digos?(?! de error)(?: \w+){0,3}? "
    r"(?:recibi\w*|lleg\w*|enviamos|enviado|por sms|por mensaje|de su (?:app|aplicaci[oó]n))"
    rf")\b(?![ -](?:{_ABOUT_IT})\b)",
    re.IGNORECASE,
)

_WRITES = re.compile(
    r"\b(?:type|enter|write|put|paste|post|leave|escrib[ae]\w*|pong[ae]\w*|pegue\w*|deje\w*)\b",
    re.IGNORECASE,
)
_IN_THE_REPLY = re.compile(
    r"^ (?:\w+ ){0,2}(?:reply|comment|ticket|message|chat|here|"
    r"respuesta|comentario|mensaje|aqu[ií])\b",
    re.IGNORECASE,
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
