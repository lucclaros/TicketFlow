"""Text out of an uploaded file: Markdown, plain text or PDF (P2.2). A file the worker cannot use
raises ExtractionError, whose reason is a fixed sentence: it never repeats the file's content."""

import io
import logging
from dataclasses import dataclass
from enum import StrEnum

from pypdf import PdfReader

from .text import normalize

MAX_PDF_PAGES = 300
MAX_TEXT_CHARACTERS = 1_000_000
"""About 300 pages of dense text, counted once normalized. The API's 5 MB upload limit lets a text
file hold more, up to 5,000,000 ASCII characters: the API cannot count the way normalizing does, so
it accepts such a file, and its job fails with this limit as the reason (R-008-3). The API's
documentation and the README give both limits."""


class FileFormat(StrEnum):
    MARKDOWN = "markdown"
    TEXT = "text"
    PDF = "pdf"


CONTENT_TYPES = {
    "text/markdown": FileFormat.MARKDOWN,
    "text/plain": FileFormat.TEXT,
    "application/pdf": FileFormat.PDF,
}
"""The content types the API stores, after sniffing the upload (T-016)."""

# pypdf logs what it repairs in a malformed file, sometimes with pieces of it. Those lines are not
# ours to keep, so only its errors are logged.
logging.getLogger("pypdf").setLevel(logging.ERROR)


@dataclass(frozen=True, slots=True)
class Page:
    number: int | None
    """The PDF page, from 1. None for a text file, which is one page."""

    text: str
    """Normalized."""


@dataclass(frozen=True, slots=True)
class Extracted:
    format: FileFormat
    pages: tuple[Page, ...]


class ExtractionError(Exception):
    def __init__(self, reason: str) -> None:
        super().__init__(reason)
        self.reason = reason


def extract(content: bytes, content_type: str) -> Extracted:
    """The file's text, normalized, page by page. Synchronous and CPU-bound: the worker runs it in a
    thread."""
    file_format = CONTENT_TYPES.get(content_type.split(";", 1)[0].strip().lower())
    if file_format is None:
        raise ExtractionError("The file's type is not supported: only Markdown, text and PDF are.")

    if file_format is FileFormat.PDF:
        pages = _pdf_pages(content)
    else:
        try:
            # utf-8-sig drops a byte order mark.
            pages = (Page(None, normalize(content.decode("utf-8-sig"))),)
        except UnicodeDecodeError:
            raise ExtractionError("The file is not UTF-8 text.") from None

    if sum(len(page.text) for page in pages) > MAX_TEXT_CHARACTERS:
        raise ExtractionError(f"The text is longer than {MAX_TEXT_CHARACTERS:,} characters.")
    if not any(page.text for page in pages):
        raise ExtractionError(
            "The file has no text. A scanned PDF would need text recognition, which is not done."
        )
    return Extracted(file_format, pages)


def _pdf_pages(content: bytes) -> tuple[Page, ...]:
    try:
        reader = PdfReader(io.BytesIO(content))
        if reader.is_encrypted:
            raise ExtractionError("The PDF is encrypted.")
        if len(reader.pages) > MAX_PDF_PAGES:
            raise ExtractionError(f"The PDF has more than {MAX_PDF_PAGES} pages.")
        return tuple(
            Page(number, normalize(page.extract_text() or ""))
            for number, page in enumerate(reader.pages, start=1)
        )
    except ExtractionError:
        raise
    except Exception:
        # pypdf raises many kinds of errors on a damaged file. Its messages can quote the file, so
        # the reason is ours.
        raise ExtractionError("The PDF could not be read.") from None
