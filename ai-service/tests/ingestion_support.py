"""What the ingestion tests share: an embedder that a test can make fail or wait, and the reader
without its child process."""

from collections.abc import Awaitable, Callable, Sequence

from ticketflow_ai.ingestion.chunking import ChunkedDocument, chunk
from ticketflow_ai.ingestion.extract import extract
from ticketflow_ai.llm.fake import HashingEmbedder
from ticketflow_ai.llm.types import EmbeddingResult


class Embedder:
    """The hashing embedder. `error` makes it fail; `before` runs before each batch."""

    def __init__(
        self,
        error: Exception | None = None,
        *,
        model: str = "fake-hashing",
        before: Callable[[], Awaitable[None]] | None = None,
    ) -> None:
        self._inner = HashingEmbedder(model=model)
        self.error = error
        self.before = before
        self.batches: list[int] = []

    @property
    def provider(self) -> str:
        return self._inner.provider

    @property
    def model(self) -> str:
        return self._inner.model

    @property
    def dimensions(self) -> int:
        return self._inner.dimensions

    async def embed_documents(self, texts: Sequence[str], *, purpose: str) -> EmbeddingResult:
        self.batches.append(len(texts))
        if self.before is not None:
            await self.before()
        if self.error is not None:
            raise self.error
        return await self._inner.embed_documents(texts, purpose=purpose)

    async def embed_query(self, text: str, *, purpose: str) -> EmbeddingResult:
        return await self._inner.embed_query(text, purpose=purpose)


async def read_here(content: bytes, content_type: str) -> ChunkedDocument:
    """The reader without its child process, which test_ingestion_reader.py covers."""
    return chunk(extract(content, content_type))
