"""The two interfaces that every provider implements (AD-09)."""

from collections.abc import Sequence
from typing import Protocol

from .types import ChatResult, EmbeddingResult, JsonObject, Message, ToolSpec


class ChatModel(Protocol):
    """Answers a conversation, with tool calls when tools are offered, or with JSON that follows a
    schema when one is given."""

    @property
    def provider(self) -> str: ...

    @property
    def model(self) -> str: ...

    async def chat(
        self,
        messages: Sequence[Message],
        *,
        purpose: str,
        tools: Sequence[ToolSpec] = (),
        output_schema: JsonObject | None = None,
    ) -> ChatResult: ...


class Embedder(Protocol):
    """Turns documents and queries into vectors of one fixed size."""

    @property
    def provider(self) -> str: ...

    @property
    def model(self) -> str: ...

    @property
    def dimensions(self) -> int: ...

    async def embed_documents(self, texts: Sequence[str], *, purpose: str) -> EmbeddingResult: ...

    async def embed_query(self, text: str, *, purpose: str) -> EmbeddingResult: ...
