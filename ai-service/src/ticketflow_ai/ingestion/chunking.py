"""Chunks for retrieval (AD-10). They follow the text's structure: a Markdown file splits at its
headings and a PDF at its pages, then each part at paragraphs, lines, sentences or words. A chunk
aims at TARGET_CHARACTERS, shares about OVERLAP_CHARACTERS with the one before it in its part, and
never has more than MAX_CHARACTERS.

MAX_CHARACTERS keeps every chunk inside the embedding model's context (R-005-4). Ollama v0.40.25
checks each input against the smaller of num_ctx (8,192 for nomic-embed-text) and the context the
model's GGUF file declares (2,048 tokens). A WordPiece token covers at least one character of the
decomposed text, so a chunk of English or Spanish, with its task prefix, stays under 2,048. The
embedder sends truncate: false: a longer input is refused with a 400, and the job fails instead of
the text being cut. Measured on 2026-12-25: the worst texts of 1,800 characters, such as Chinese or
punctuation, take 1,806 tokens."""

import re
from collections.abc import Iterator
from dataclasses import dataclass

from .extract import Extracted, FileFormat

TARGET_CHARACTERS = 1_500
OVERLAP_CHARACTERS = 200
MAX_CHARACTERS = 1_800
HEADING_MAX_LENGTH = 500
"""KbChunks.Heading's length."""

PAGE_SEPARATOR = "\n\n"
"""Between the pages of a PDF, in the document's text."""

_BREAKS = ("\n\n", "\n", ". ", "? ", "! ", "; ", ", ", " ")
"""Where a chunk may end, best first."""

_ATX_HEADING = re.compile(r"^(#{1,6}) +(.+?)(?: +#+)? *$")
_FENCE = re.compile(r"^ {0,3}(```|~~~)")
_SPACE = re.compile(r"\s")


@dataclass(frozen=True, slots=True)
class Chunk:
    text: str
    heading: str | None
    """A Markdown chunk's headings, outermost first, joined by " > "."""
    page: int | None
    start: int
    """Offsets into the document's text, in characters: `text == document_text[start:end]`."""
    end: int


@dataclass(frozen=True, slots=True)
class ChunkedDocument:
    text: str
    """The whole normalized text, its pages joined by a blank line. Its hash finds duplicates."""
    chunks: tuple[Chunk, ...]


@dataclass(frozen=True, slots=True)
class _Part:
    start: int
    end: int
    heading: str | None
    page: int | None


def chunk(extracted: Extracted) -> ChunkedDocument:
    parts: list[_Part] = []
    offset = 0
    for index, page in enumerate(extracted.pages):
        if index:
            offset += len(PAGE_SEPARATOR)
        if extracted.format is FileFormat.MARKDOWN:
            parts.extend(
                _Part(offset + start, offset + end, heading, page.number)
                for start, end, heading in _markdown_sections(page.text)
            )
        elif page.text:
            parts.append(_Part(offset, offset + len(page.text), None, page.number))
        offset += len(page.text)

    text = PAGE_SEPARATOR.join(page.text for page in extracted.pages)
    chunks = tuple(piece for part in parts for piece in _split(text, part))
    return ChunkedDocument(text, chunks)


def _markdown_sections(text: str) -> list[tuple[int, int, str | None]]:
    """(start, end, headings) for each part that starts at a heading, plus the text before the
    first one. Lines in code fences are never headings. A part with nothing under its heading is
    left out: the next part's heading names it, if it is a parent."""
    sections: list[tuple[int, int, str | None]] = []
    path: list[tuple[int, str]] = []
    start, heading, body = 0, None, False
    in_fence = False
    position = 0
    for line in text.split("\n"):
        line_start = position
        position += len(line) + 1
        if _FENCE.match(line):
            in_fence = not in_fence
        match = None if in_fence else _ATX_HEADING.match(line)
        if match is None:
            body = body or bool(line.strip())
            continue
        if body:
            sections.append((start, line_start, heading))
        level, title = len(match.group(1)), match.group(2).strip()
        path = [(other, name) for other, name in path if other < level] + [(level, title)]
        heading = " > ".join(name for _, name in path)[:HEADING_MAX_LENGTH]
        start, body = line_start, False
    if body:
        sections.append((start, len(text), heading))
    return sections


def _split(text: str, part: _Part) -> Iterator[Chunk]:
    start = _skip_space(text, part.start, part.end)
    while start < part.end:
        stop = _stop(text, start, part.end)
        end = _trim_end(text, start, stop)
        if end > start:
            yield Chunk(text[start:end], part.heading, part.page, start, end)
        if stop >= part.end:
            return
        start = _skip_space(text, _overlap_start(text, start, stop), part.end)


def _stop(text: str, start: int, end: int) -> int:
    if end - start <= TARGET_CHARACTERS:
        return end
    for separator in _BREAKS:
        cut = text.rfind(separator, start + TARGET_CHARACTERS // 2, start + TARGET_CHARACTERS)
        if cut != -1:
            return cut + len(separator)
    # One long word or line: cut at the maximum.
    return min(end, start + MAX_CHARACTERS)


def _overlap_start(text: str, start: int, stop: int) -> int:
    """Where the next chunk starts: at a word about OVERLAP_CHARACTERS before this one ends."""
    target = stop - OVERLAP_CHARACTERS
    if target <= start:
        return stop
    space = _SPACE.search(text, target, stop)
    return space.end() if space else stop


def _skip_space(text: str, position: int, end: int) -> int:
    while position < end and text[position].isspace():
        position += 1
    return position


def _trim_end(text: str, start: int, end: int) -> int:
    while end > start and text[end - 1].isspace():
        end -= 1
    return end
