"""Ollama through its HTTP API (AD-09): chat with tools and JSON-schema output, and embeddings.

Every request sets `keep_alive`, at most 2 minutes, so the model stays loaded within a run but not
after it (D-010). `unload` frees the memory as soon as the work is done.
"""

import json
from collections.abc import Sequence
from typing import Any

from .calls import JsonClient, log_usage
from .errors import ModelInputTooLongError, ModelOutputError
from .types import ChatResult, EmbeddingResult, JsonObject, Message, ToolCall, ToolSpec, Usage

PROVIDER = "ollama"

# nomic-embed-text was trained with these task prefixes, and retrieves better with them.
_TASK_PREFIXES = {"nomic-embed-text": ("search_document: ", "search_query: ")}


def task_prefixes(model: str) -> tuple[str, str]:
    """What goes before a document and before a query, for this model."""
    return _TASK_PREFIXES.get(model.split(":", 1)[0], ("", ""))


def _keep_alive(seconds: int) -> str:
    return f"{seconds}s"


def _count(body: JsonObject, field: str) -> int:
    value = body.get(field, 0)
    return value if isinstance(value, int) and not isinstance(value, bool) and value >= 0 else 0


class OllamaChatModel:
    def __init__(
        self,
        http: JsonClient,
        *,
        model: str,
        keep_alive_seconds: int,
        think: bool = False,
        temperature: float = 0.0,
    ) -> None:
        self._http = http
        self._model = model
        self._keep_alive = _keep_alive(keep_alive_seconds)
        self._think = think
        self._temperature = temperature

    @property
    def provider(self) -> str:
        return PROVIDER

    @property
    def model(self) -> str:
        return self._model

    @property
    def think(self) -> bool:
        return self._think

    async def chat(
        self,
        messages: Sequence[Message],
        *,
        purpose: str,
        tools: Sequence[ToolSpec] = (),
        output_schema: JsonObject | None = None,
    ) -> ChatResult:
        payload: JsonObject = {
            "model": self._model,
            "messages": [_message(message) for message in messages],
            "stream": False,
            "keep_alive": self._keep_alive,
            # Always explicit: some models, such as Qwen3, think unless told not to (D-016).
            "think": self._think,
            "options": {"temperature": self._temperature},
            # A prompt longer than the context fails, instead of losing its start without a word
            # (R-012-1). An answer that fills the context stops there, instead of dropping the
            # prompt's start to go on.
            "truncate": False,
            "shift": False,
        }
        if tools:
            payload["tools"] = [_tool(tool) for tool in tools]
        if output_schema is not None:
            payload["format"] = output_schema

        answer = await self._http.post("/api/chat", payload, model=self._model)
        usage = Usage(
            provider=PROVIDER,
            model=self._model,
            purpose=purpose,
            input_tokens=_count(answer.body, "prompt_eval_count"),
            output_tokens=_count(answer.body, "eval_count"),
            latency_ms=answer.latency_ms,
            attempts=answer.attempts,
        )
        log_usage(usage, "chat")
        if answer.body.get("done_reason") == "length":
            raise ModelInputTooLongError(
                "filled its context before it finished the answer",
                provider=PROVIDER,
                model=self._model,
                attempts=answer.attempts,
                usage=usage,
            )
        message = answer.body.get("message")
        content = message.get("content", "") if isinstance(message, dict) else None
        if not isinstance(message, dict) or not isinstance(content, str):
            raise self._malformed("the answer has no message", usage)
        return ChatResult(content, self._tool_calls(message.get("tool_calls"), usage), usage)

    def _tool_calls(self, raw: Any, usage: Usage) -> tuple[ToolCall, ...]:
        if raw is None:
            return ()
        if not isinstance(raw, list):
            raise self._malformed("its tool calls are not a list", usage)
        calls: list[ToolCall] = []
        for item in raw:
            function = item.get("function") if isinstance(item, dict) else None
            name = function.get("name") if isinstance(function, dict) else None
            arguments = function.get("arguments", {}) if isinstance(function, dict) else None
            if isinstance(arguments, str):
                # Some models send the arguments as a JSON string.
                try:
                    arguments = json.loads(arguments)
                except json.JSONDecodeError:
                    arguments = None
            if not isinstance(name, str) or not name or not isinstance(arguments, dict):
                raise self._malformed("a tool call is malformed", usage)
            calls.append(ToolCall(name, arguments))
        return tuple(calls)

    def _malformed(self, reason: str, usage: Usage) -> ModelOutputError:
        return ModelOutputError(
            reason, provider=PROVIDER, model=self._model, attempts=usage.attempts, usage=usage
        )


class OllamaEmbedder:
    def __init__(
        self, http: JsonClient, *, model: str, dimensions: int, keep_alive_seconds: int
    ) -> None:
        self._http = http
        self._model = model
        self._dimensions = dimensions
        self._keep_alive = _keep_alive(keep_alive_seconds)
        self._document_prefix, self._query_prefix = task_prefixes(model)

    @property
    def provider(self) -> str:
        return PROVIDER

    @property
    def model(self) -> str:
        return self._model

    @property
    def dimensions(self) -> int:
        return self._dimensions

    async def embed_documents(self, texts: Sequence[str], *, purpose: str) -> EmbeddingResult:
        return await self._embed([self._document_prefix + text for text in texts], purpose)

    async def embed_query(self, text: str, *, purpose: str) -> EmbeddingResult:
        return await self._embed([self._query_prefix + text], purpose)

    async def _embed(self, inputs: list[str], purpose: str) -> EmbeddingResult:
        if not inputs:
            return EmbeddingResult((), Usage(PROVIDER, self._model, purpose, 0, 0, 0.0, 0))

        payload: JsonObject = {
            "model": self._model,
            "input": inputs,
            "keep_alive": self._keep_alive,
            # A text longer than the model's context fails, instead of being cut without a word
            # (R-005-4). The worker's chunks stay far below it.
            "truncate": False,
        }
        answer = await self._http.post("/api/embed", payload, model=self._model)
        raw = answer.body.get("embeddings")
        if not isinstance(raw, list) or len(raw) != len(inputs):
            raise ModelOutputError(
                "the answer does not have one vector per text",
                provider=PROVIDER,
                model=self._model,
                attempts=answer.attempts,
            )
        vectors = tuple(self._vector(item, answer.attempts) for item in raw)

        usage = Usage(
            provider=PROVIDER,
            model=self._model,
            purpose=purpose,
            input_tokens=_count(answer.body, "prompt_eval_count"),
            output_tokens=0,
            latency_ms=answer.latency_ms,
            attempts=answer.attempts,
        )
        log_usage(usage, "embed")
        return EmbeddingResult(vectors, usage)

    def _vector(self, item: Any, attempts: int) -> tuple[float, ...]:
        if (
            not isinstance(item, list)
            or len(item) != self._dimensions
            or not all(isinstance(x, int | float) and not isinstance(x, bool) for x in item)
        ):
            raise ModelOutputError(
                f"a vector does not have {self._dimensions} numbers",
                provider=PROVIDER,
                model=self._model,
                attempts=attempts,
            )
        return tuple(float(x) for x in item)


async def unload(http: JsonClient, model: str) -> None:
    """Asks Ollama to free the model's memory now (`keep_alive` 0), whatever the run's outcome."""
    await http.post("/api/generate", {"model": model, "keep_alive": 0}, model=model)


def _message(message: Message) -> JsonObject:
    converted: JsonObject = {"role": message.role, "content": message.content}
    if message.tool_calls:
        converted["tool_calls"] = [
            {"function": {"name": call.name, "arguments": call.arguments}}
            for call in message.tool_calls
        ]
    if message.tool_name is not None:
        converted["tool_name"] = message.tool_name
    return converted


def _tool(tool: ToolSpec) -> JsonObject:
    return {
        "type": "function",
        "function": {
            "name": tool.name,
            "description": tool.description,
            "parameters": tool.parameters,
        },
    }
