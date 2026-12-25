"""Finds text that asks a person for a password or a sign-in code, or offers to send one.

Support never needs one, and a small model asks for it anyway, whatever its prompt says. The check
is a pattern in English and Spanish, the languages the drafts are read in here: a verb that asks,
then the secret, in one sentence, with nothing between them that changes what is asked for.

It lets through what people do write: "do not send your password", "confirm whether you typed your
password", "reset your password", "the password policy". It misses other languages, a request
spread over two sentences, passives ("your password is required") and unusual words for the
secret. So it lowers the risk, and a person still reads the draft before sending it (AD-07).
"""

import re

_ASKS = (
    r"provide|send|share|give|tell|include|confirm|verify|specify|supply|submit|state|"
    r"ask(?:ing)?|request|reply with|respond with|let (?:us|me) know|what(?:'s| is| are)|"
    r"(?:we|i)(?:'ll| will)?(?: also)? (?:need|require)|(?:can|could|may) (?:we|i) have|"
    r"env[ií]\w*|mand[ae]\w*|proporcion\w*|facilit\w*|indi(?:que|ca|car|quen)\w*|compart\w*|"
    r"d[ií]ga\w*|d[ae]nos|confirm[ea]\w*|pas[ae]nos|pedir\w*|pida\w*|solicit\w*|"
    r"necesit(?:o|amos)|cu[aá]l es"
)
_SOMETHING_ELSE = (
    r"whether|if|when|about|how|why|that|which|who|asking|asked|asks|without|not|never|"
    r"reset\w*|chang\w*|typed|type|entered|enter|used|expired|forgot\w*|lock\w*|recover\w*|"
    r"si|cu[aá]ndo|sobre|que|c[oó]mo|sin|no|nunca|restablec\w*|cambi\w*|escribi\w*|ingres\w*|"
    r"recuper\w*|olvid\w*|bloque\w*|desbloque\w*"
)
_CREDENTIAL = (
    r"(?:passwords?|passcodes?|pass ?phrases?|credentials|pin|otp|"
    r"(?:mfa|2fa|otp|verification|security|sign-?in|log-?in|authentication|authenticator|"
    r"one-time|recovery|backup|access|sms|six-digit|6-digit)(?: \w+)? codes?|"
    r"contraseñas?|claves?|credenciales|"
    r"c[oó]digos?(?: \w+)? de (?:verificaci[oó]n|seguridad|acceso|autenticaci[oó]n|"
    r"recuperaci[oó]n|un solo uso|inicio de sesi[oó]n))"
)
_ABOUT_IT = (
    r"reset|polic\w+|manager|prompts?|page|screen|error|errors|issues?|problems?|change|expir\w+|"
    r"requirements?|recovery|method|email|e-mail|field|form|status|history"
)
_REQUEST = re.compile(
    rf"(?<!\bnot )(?<!n't )(?<!n\u2019t )(?<!\bnever )(?<!\bno )(?<!\bnunca )"
    rf"\b(?:{_ASKS})\b(?:(?!\b(?:{_SOMETHING_ELSE})\b)[^.!?\n]|\.(?=\w|,))*?"
    rf"\b{_CREDENTIAL}\b(?![ -](?:{_ABOUT_IT})\b)",
    re.IGNORECASE,
)


def asks_for_a_secret(text: str) -> bool:
    return _REQUEST.search(text) is not None
