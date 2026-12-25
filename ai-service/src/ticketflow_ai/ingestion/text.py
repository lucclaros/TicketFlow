"""Normalized text (AD-10): what the worker chunks, embeds and hashes. Two files whose text differs
only in encoding details, line endings or spacing give the same text, and so the same hash."""

import hashlib
import re
import unicodedata

# Control characters, except the tab and the line feed. PostgreSQL's text type refuses NUL.
_CONTROL = re.compile(r"[\x00-\x08\x0b-\x1f\x7f]")
_LINE_BREAKS = re.compile(r"\r\n|[\r\u2028\u2029\x85]")
_TRAILING_SPACE = re.compile(r"[ \t]+\n")
_BLANK_LINES = re.compile(r"\n{3,}")
_SURROGATES = re.compile(r"[\ud800-\udfff]")


def normalize(text: str) -> str:
    """NFC, `\\n` line breaks, tabs as spaces, no other control characters, no spaces at the end of
    a line, at most one blank line in a row, and nothing blank at either end.

    A PDF's own character map can give surrogates, which pypdf keeps and UTF-8 cannot encode
    (R-008-2): a pair split in two characters is joined, and a lone one becomes U+FFFD."""
    if _SURROGATES.search(text):
        text = text.encode("utf-16-le", "surrogatepass").decode("utf-16-le", "replace")
    text = unicodedata.normalize("NFC", text)
    text = _LINE_BREAKS.sub("\n", text)
    text = _CONTROL.sub("", text.replace("\t", " "))
    text = _TRAILING_SPACE.sub("\n", text + "\n")
    return _BLANK_LINES.sub("\n\n", text).strip()


def text_hash(text: str) -> bytes:
    """SHA-256 of the normalized text, as UTF-8: what KbDocuments.NormalizedHash holds."""
    return hashlib.sha256(text.encode("utf-8")).digest()
