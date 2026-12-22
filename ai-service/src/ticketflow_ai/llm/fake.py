"""The fake provider (AD-09), deterministic and used by every automated test.

`FakeChatModel` answers from a script and keeps every conversation it received, so a test can check
what a model would have seen. `HashingEmbedder` hashes words into the vector, so texts that share
words are close, and retrieval tests are meaningful against real pgvector.
"""

import hashlib
import json
import math
import re
from collections import deque
from collections.abc import Callable, Iterable, Sequence
from dataclasses import dataclass
from typing import Any

from .calls import log_usage
from .errors import ModelError
from .types import ChatResult, EmbeddingResult, JsonObject, Message, ToolCall, ToolSpec, Usage

PROVIDER = "fake"
DEFAULT_REPLY = "This answer comes from the fake model."

_WORDS = re.compile(r"\w+")


def _words(text: str) -> list[str]:
    return _WORDS.findall(text.casefold())


@dataclass(frozen=True, slots=True)
class Reply:
    content: str = ""
    tool_calls: tuple[ToolCall, ...] = ()


@dataclass(frozen=True, slots=True)
class ReceivedCall:
    messages: tuple[Message, ...]
    tools: tuple[ToolSpec, ...]
    output_schema: JsonObject | None
    purpose: str


ScriptStep = Reply | ModelError | Callable[[ReceivedCall], Reply]
"""A reply; an error to raise, to script a failure; or a function that builds the reply."""


def schema_example(schema: JsonObject) -> Any:
    """The simplest value that follows a JSON schema, with `DEFAULT_REPLY` in each string. It covers
    the keywords of the service's own output schemas."""
    if "enum" in schema:
        return schema["enum"][0]
    match schema.get("type"):
        case "object":
            properties: JsonObject = schema.get("properties", {})
            return {
                name: schema_example(properties[name])
                for name in schema.get("required", [])
                if name in properties
            }
        case "array":
            item: JsonObject = schema.get("items", {})
            return [schema_example(item) for _ in range(schema.get("minItems", 0))]
        case "string":
            return DEFAULT_REPLY[: schema.get("maxLength", len(DEFAULT_REPLY))]
        case "integer" | "number":
            return schema.get("minimum", 0)
        case "boolean":
            return False
        case _:
            return None


class FakeChatModel:
    """With a script, each call takes its next step, and running out of steps is an error in the
    test. Without one, every call gets `DEFAULT_REPLY`, or the simplest JSON that follows its output
    schema, so the service runs end to end with the fake provider."""

    def __init__(
        self, script: Iterable[ScriptStep] | None = None, *, model: str = "fake-chat"
    ) -> None:
        self._script = deque(script) if script is not None else None
        self._model = model
        self.calls: list[ReceivedCall] = []

    @property
    def provider(self) -> str:
        return PROVIDER

    @property
    def model(self) -> str:
        return self._model

    async def chat(
        self,
        messages: Sequence[Message],
        *,
        purpose: str,
        tools: Sequence[ToolSpec] = (),
        output_schema: JsonObject | None = None,
    ) -> ChatResult:
        call = ReceivedCall(tuple(messages), tuple(tools), output_schema, purpose)
        self.calls.append(call)

        if self._script is None:
            step: ScriptStep = Reply(
                DEFAULT_REPLY
                if output_schema is None
                else json.dumps(schema_example(output_schema), ensure_ascii=False)
            )
        elif self._script:
            step = self._script.popleft()
        else:
            raise RuntimeError("The fake chat model's script has no step left.")
        if isinstance(step, ModelError):
            raise step
        reply = step if isinstance(step, Reply) else step(call)

        output = " ".join([reply.content, *(str(c.arguments) for c in reply.tool_calls)])
        usage = Usage(
            provider=PROVIDER,
            model=self._model,
            purpose=purpose,
            input_tokens=sum(len(_words(message.content)) for message in messages),
            output_tokens=len(_words(output)),
            latency_ms=0.0,
            attempts=1,
        )
        log_usage(usage, "chat")
        return ChatResult(reply.content, reply.tool_calls, usage)


class HashingEmbedder:
    """Each word adds +1 or -1 at a position chosen by its hash, and the vector is normalized. The
    same text always gives the same vector, on every machine. A text without words gives the zero
    vector."""

    def __init__(self, dimensions: int = 768, *, model: str = "fake-hashing") -> None:
        if dimensions < 1:
            raise ValueError("dimensions must be positive")
        self._dimensions = dimensions
        self._model = model

    @property
    def provider(self) -> str:
        return PROVIDER

    @property
    def model(self) -> str:
        return self._model

    @property
    def dimensions(self) -> int:
        return self._dimensions

    def vector(self, text: str) -> tuple[float, ...]:
        values = [0.0] * self._dimensions
        for word in _words(text):
            number = int.from_bytes(hashlib.blake2b(word.encode(), digest_size=8).digest(), "big")
            values[number % self._dimensions] += 1.0 if number >> 63 else -1.0
        norm = math.sqrt(sum(value * value for value in values))
        return tuple(value / norm for value in values) if norm else tuple(values)

    async def embed_documents(self, texts: Sequence[str], *, purpose: str) -> EmbeddingResult:
        return self._embed(texts, purpose)

    async def embed_query(self, text: str, *, purpose: str) -> EmbeddingResult:
        return self._embed([text], purpose)

    def _embed(self, texts: Sequence[str], purpose: str) -> EmbeddingResult:
        usage = Usage(
            provider=PROVIDER,
            model=self._model,
            purpose=purpose,
            input_tokens=sum(len(_words(text)) for text in texts),
            output_tokens=0,
            latency_ms=0.0,
            attempts=1,
        )
        log_usage(usage, "embed")
        return EmbeddingResult(tuple(self.vector(text) for text in texts), usage)
