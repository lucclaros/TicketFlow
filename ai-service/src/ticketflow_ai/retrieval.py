"""Retrieval (P3.1): the knowledge base's chunks nearest to a question, by cosine distance.

The TicketFlow API decides which audiences a search may read, from its user's role. The filter is
part of the query, so a chunk outside them is never read (AD-04). Only vectors of the model that
embedded the question are compared: two models' vectors have nothing in common."""

import time
from collections.abc import Callable, Sequence
from dataclasses import dataclass
from typing import Any, Literal
from uuid import UUID

from .ingestion.store import DATABASE_ERRORS, vector_literal
from .ingestion.text import normalize
from .llm.base import Embedder
from .llm.errors import ModelError
from .llm.types import Usage

Audience = Literal["Staff", "Everyone"]

_SEARCH = """
SELECT c."Id", c."DocumentId", d."Title", c."Heading", c."Page", c."Text",
    1 - (c."Embedding" <=> $1::text::vector) AS similarity, d."Audience"
FROM ai."KbChunks" AS c JOIN ai."KbDocuments" AS d ON d."Id" = c."DocumentId"
WHERE d."Audience" = ANY($2::text[])
    AND c."Model" = $3
    -- Also leaves out the NaN that a zero vector gives: PostgreSQL sorts it above every number.
    AND (c."Embedding" <=> $1::text::vector) <= $4
ORDER BY c."Embedding" <=> $1::text::vector, c."Id"
LIMIT $5
"""


class RetrievalError(Exception):
    """The database could not answer. The message names only the error's type."""


@dataclass(frozen=True, slots=True)
class Passage:
    chunk_id: UUID
    document_id: UUID
    title: str
    heading: str | None
    page: int | None
    text: str
    similarity: float
    audience: Audience = "Staff"


class Retriever:
    def __init__(self, pool: Any, embedder: Embedder, *, min_similarity: float) -> None:
        self._pool = pool
        self._embedder = embedder
        self._min_similarity = min_similarity

    @property
    def model(self) -> str:
        return self._embedder.model

    async def search(
        self,
        query: str,
        audiences: Sequence[Audience],
        *,
        top_k: int,
        record: Callable[[Usage], None] | None = None,
    ) -> list[Passage]:
        """At most top_k passages, the nearest first. None when nothing is similar enough. `record`
        receives the usage of the embedding call, also when it fails."""
        text = normalize(query)
        if not any(character.isalnum() for character in text):
            # Punctuation alone still gets a vector, and it can pass the threshold (R-011-1).
            return []
        started = time.perf_counter()
        try:
            embedded = await self._embedder.embed_query(text, purpose="retrieval")
        except ModelError as error:
            if record is not None:
                record(error.failed_usage("retrieval", (time.perf_counter() - started) * 1000))
            raise
        if record is not None:
            record(embedded.usage)
        [vector] = embedded.vectors
        try:
            rows = await self._pool.fetch(
                _SEARCH,
                vector_literal(vector),
                list(audiences),
                self._embedder.model,
                1 - self._min_similarity,
                top_k,
            )
        except DATABASE_ERRORS as error:
            raise RetrievalError(type(error).__name__) from None
        return [
            Passage(row[0], row[1], str(row[2]), row[3], row[4], str(row[5]), float(row[6]), row[7])
            for row in rows
        ]
