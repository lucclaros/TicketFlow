"""The documents of the evaluation, chunked and embedded as the ingestion worker does, in memory.

`MemoryPool` answers the retriever's query with the same rules as PostgreSQL, so the evaluation runs
the real `Retriever` and needs no database. A test compares the two.
"""

import json
import math
from collections.abc import Sequence
from dataclasses import dataclass
from typing import Any
from uuid import UUID, uuid5

from ..ingestion.chunking import chunk
from ..ingestion.extract import extract
from ..llm.base import Embedder
from ..llm.errors import ModelInputTooLongError
from ..retrieval import Audience
from .dataset import Document

NAMESPACE = UUID("0193a5b0-0000-7000-8000-00000000e7a1")
PURPOSE = "evaluation"


@dataclass(frozen=True, slots=True)
class StoredChunk:
    id: UUID
    document: Document
    section: str
    """The last of its headings."""
    heading: str | None
    page: int | None
    text: str
    model: str
    vector: tuple[float, ...]


class MemoryPool:
    def __init__(self, chunks: Sequence[StoredChunk]) -> None:
        self._chunks = chunks

    async def fetch(self, _: str, *arguments: Any) -> list[tuple[Any, ...]]:
        literal, audiences, model, max_distance, limit = arguments
        query = json.loads(literal)
        rows = []
        for stored in self._chunks:
            if stored.document.audience not in audiences or stored.model != model:
                continue
            similarity = cosine(query, stored.vector)
            # As in the query: without a similarity, which a zero vector gives, it is left out.
            if similarity is not None and 1 - similarity <= max_distance:
                rows.append((1 - similarity, stored.id, stored, similarity))
        rows.sort(key=lambda row: row[:2])
        return [
            (
                stored.id,
                uuid5(NAMESPACE, stored.document.name),
                stored.document.title,
                stored.heading,
                stored.page,
                stored.text,
                similarity,
                stored.document.audience,
            )
            for _, _, stored, similarity in rows[:limit]
        ]


def cosine(a: Sequence[float], b: Sequence[float]) -> float | None:
    norm = math.sqrt(sum(x * x for x in a)) * math.sqrt(sum(y * y for y in b))
    return sum(x * y for x, y in zip(a, b, strict=True)) / norm if norm else None


@dataclass(frozen=True, slots=True)
class Corpus:
    chunks: tuple[StoredChunk, ...]
    too_long: tuple[tuple[str, str], ...]
    """The document and section of each chunk that does not fit the embedding model."""

    @property
    def pool(self) -> MemoryPool:
        return MemoryPool(self.chunks)

    def named(self, chunk_id: UUID | str) -> tuple[str, str]:
        found = next(c for c in self.chunks if str(c.id) == str(chunk_id))
        return found.document.name, found.section

    def text(self, document: str, section: str) -> str:
        return "\n".join(
            c.text for c in self.chunks if (c.document.name, c.section) == (document, section)
        )


async def build(documents: Sequence[Document], embedder: Embedder) -> Corpus:
    chunks: list[StoredChunk] = []
    too_long: list[tuple[str, str]] = []
    for document in documents:
        pieces = chunk(extract(document.content, "text/markdown")).chunks
        for number, piece in enumerate(pieces):
            section = (piece.heading or "").rsplit(" > ", 1)[-1]
            try:
                embedded = await embedder.embed_documents([piece.text], purpose=PURPOSE)
            except ModelInputTooLongError:
                too_long.append((document.name, section))
                continue
            [vector] = embedded.vectors
            chunks.append(
                StoredChunk(
                    uuid5(NAMESPACE, f"{document.name}#{number}"),
                    document,
                    section,
                    piece.heading,
                    piece.page,
                    piece.text,
                    embedder.model,
                    vector,
                )
            )
    return Corpus(tuple(chunks), tuple(too_long))


def windows(documents: Sequence[Document], names: tuple[str, ...], size: int) -> list[str]:
    """Pieces of exactly `size` characters of ordinary prose, to see whether they fit a model. Texts
    that are shorter than one are repeated."""
    text = "\n\n".join(d.content.decode() for d in documents if d.name in names)
    text += text[: max(0, size - len(text))]
    return [text[start : start + size] for start in range(0, len(text) - size + 1, size)]


AUDIENCES: list[Audience] = ["Staff", "Everyone"]
