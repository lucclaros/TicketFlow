"""Anthropic's Messages API through its official SDK (AD-09): chat with tools and JSON-schema
output.

No sampling parameter is sent: current models refuse them. The effort says how much a model thinks.
"""

from collections.abc import Sequence
from typing import Any

import anthropic
import httpx2
from anthropic.types import Message as Reply

from .calls import Retrier, log_usage
from .errors import ModelError, ModelInputTooLongError, ModelOutputError, ModelRejectedError
from .sdk import SdkErrors, call, client_options, quiet, without_variables
from .types import ChatResult, JsonObject, Message, Prices, ToolCall, ToolSpec, Usage

PROVIDER = "anthropic"
BASE_URL = "https://api.anthropic.com"
"""Fixed, whatever ANTHROPIC_BASE_URL says."""

MAX_OUTPUT_TOKENS = 16_000
"""Thinking included. What the service asks for takes a small part of it."""

ERRORS = SdkErrors(
    timeout=anthropic.APITimeoutError,
    connection=anthropic.APIConnectionError,
    status=anthropic.APIStatusError,
    base=anthropic.AnthropicError,
)

quiet("anthropic")


def anthropic_client(
    api_key: str, *, timeout_seconds: float, transport: httpx2.AsyncBaseTransport | None = None
) -> anthropic.AsyncAnthropic:
    with without_variables("ANTHROPIC_"):
        return anthropic.AsyncAnthropic(
            api_key=api_key,
            base_url=BASE_URL,
            max_retries=0,
            timeout=timeout_seconds,
            http_client=anthropic.DefaultAsyncHttpxClient(
                **client_options(timeout_seconds, transport)
            ),
        )


class AnthropicChatModel:
    def __init__(
        self,
        client: anthropic.AsyncAnthropic,
        retrier: Retrier,
        *,
        model: str,
        effort: str,
        prices: Prices,
    ) -> None:
        self._client = client
        self._retrier = retrier
        self._model = model
        self._effort = effort
        self._prices = prices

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
        output: JsonObject = {"effort": self._effort}
        if output_schema is not None:
            # The API refuses some keywords, such as maxLength: the SDK moves them to descriptions,
            # and the caller checks them in the answer (AD-08).
            schema = anthropic.transform_schema(output_schema)
            output["format"] = {"type": "json_schema", "schema": schema}
        request: dict[str, Any] = {
            "model": self._model,
            "max_tokens": MAX_OUTPUT_TOKENS,
            "messages": _messages(messages),
            "output_config": output,
        }
        system = "\n\n".join(m.content for m in messages if m.role == "system")
        if system:
            request["system"] = system
        if tools:
            request["tools"] = [
                {"name": t.name, "description": t.description, "input_schema": t.parameters}
                for t in tools
            ]

        async def send() -> Reply:
            reply: Reply = await self._client.messages.create(**request)
            return reply

        answer = await call(self._retrier, send, model=self._model, expected=Reply, errors=ERRORS)
        reply = answer.body
        usage = self._usage(reply, purpose, answer.attempts, answer.latency_ms)
        log_usage(usage, "chat")
        # Before the content: an answer that stopped for another reason can hold half a call.
        if reply.stop_reason not in ("end_turn", "tool_use"):
            raise self._stopped(reply.stop_reason, usage)

        texts = [block.text for block in reply.content if block.type == "text"]
        calls: list[ToolCall] = []
        if reply.stop_reason == "tool_use":
            for block in reply.content:
                if block.type == "tool_use":
                    if not isinstance(block.input, dict):
                        raise self._error(ModelOutputError, "a tool call is malformed", usage)
                    calls.append(ToolCall(block.name, block.input, block.id))
        return ChatResult(
            # With a schema, the last text is the JSON.
            "".join(texts if output_schema is None else texts[-1:]),
            tuple(calls),
            usage,
            replay=tuple(block.to_dict(mode="json") for block in reply.content),
        )

    def _usage(self, reply: Reply, purpose: str, attempts: int, latency_ms: float) -> Usage:
        counts = reply.usage
        cached = counts.cache_read_input_tokens or 0
        written = counts.cache_creation_input_tokens or 0
        return Usage(
            provider=PROVIDER,
            model=self._model,
            purpose=purpose,
            # Anthropic's input_tokens leaves the cache's out.
            input_tokens=counts.input_tokens + cached + written,
            output_tokens=counts.output_tokens,
            latency_ms=latency_ms,
            attempts=attempts,
            cost=self._prices.cost(
                input=counts.input_tokens,
                output=counts.output_tokens,
                cached=cached,
                written=written,
            ),
        )

    def _stopped(self, reason: str | None, usage: Usage) -> ModelError:
        match reason:
            case "refusal":
                return self._error(ModelRejectedError, "declined to answer", usage)
            case "model_context_window_exceeded":
                return self._error(
                    ModelInputTooLongError,
                    "filled its context before it finished the answer",
                    usage,
                )
            case "max_tokens":
                return self._error(
                    ModelOutputError, "reached its output limit before it finished", usage
                )
            case "schema_enforcement_failed":
                return self._error(ModelOutputError, "could not follow the output schema", usage)
            case _:
                return self._error(ModelOutputError, "stopped before it finished", usage)

    def _error(self, kind: type[ModelError], reason: str, usage: Usage) -> ModelError:
        return kind(
            reason, provider=PROVIDER, model=self._model, attempts=usage.attempts, usage=usage
        )


def _messages(messages: Sequence[Message]) -> list[JsonObject]:
    converted: list[JsonObject] = []
    results: list[JsonObject] | None = None
    """The tool results in a row: the API wants all of an answer's in one message."""
    for message in messages:
        if message.role == "tool":
            if results is None:
                results = []
                converted.append({"role": "user", "content": results})
            results.append(
                {
                    "type": "tool_result",
                    "tool_use_id": message.tool_call_id,
                    "content": message.content,
                }
            )
            continue
        results = None
        if message.role == "user":
            converted.append({"role": "user", "content": message.content})
        elif message.role == "assistant" and (blocks := _blocks(message)):
            converted.append({"role": "assistant", "content": blocks})
    return converted


def _blocks(message: Message) -> list[JsonObject]:
    if message.replay:
        # Unchanged: thinking blocks are only accepted back as they came.
        return list(message.replay)
    # The API refuses an empty text.
    blocks: list[JsonObject] = (
        [{"type": "text", "text": message.content}] if message.content.strip() else []
    )
    return blocks + [
        {"type": "tool_use", "id": call.id, "name": call.name, "input": call.arguments}
        for call in message.tool_calls
    ]
