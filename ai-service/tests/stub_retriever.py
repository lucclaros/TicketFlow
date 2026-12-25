"""A retriever that finds what a test gives it, without a database."""

from collections.abc import Callable, Sequence

from ticketflow_ai.llm.fake import HashingEmbedder
from ticketflow_ai.llm.types import Usage
from ticketflow_ai.retrieval import Audience, Passage, Retriever


class StubRetriever(Retriever):
    def __init__(self, passages: Sequence[Passage] = (), error: Exception | None = None) -> None:
        super().__init__(None, HashingEmbedder(), min_similarity=0.1)
        self.passages = list(passages)
        self.error = error
        self.searches: list[tuple[str, list[str]]] = []

    async def search(
        self,
        query: str,
        audiences: Sequence[Audience],
        *,
        top_k: int,
        record: Callable[[Usage], None] | None = None,
    ) -> list[Passage]:
        self.searches.append((query, list(audiences)))
        if self.error is not None:
            raise self.error
        embedded = await HashingEmbedder().embed_query(query, purpose="retrieval")
        if record is not None:
            record(embedded.usage)
        return self.passages[:top_k]
