"""OpenAI through its official SDK (AD-09): the Responses API, with tools and JSON-schema output,
and embeddings.

OpenAI is asked not to store the answers, so the conversation goes whole in every request.
"""

import json
from collections.abc import Sequence
from typing import Any

import httpx2
import openai
from openai.types import CreateEmbeddingResponse
from openai.types.responses import Response

from .calls import Retrier, log_usage
from .errors import ModelError, ModelOutputError, ModelRejectedError, ModelUnavailableError
from .sdk import SdkErrors, call, client_options, quiet, without_variables
from .types import (
    ChatResult,
    EmbeddingResult,
    JsonObject,
    Message,
    Prices,
    ToolCall,
    ToolSpec,
    Usage,
)

PROVIDER = "openai"
BASE_URL = "https://api.openai.com/v1"
"""Fixed, whatever OPENAI_BASE_URL says."""

MAX_OUTPUT_TOKENS = 25_000
"""Reasoning included: what OpenAI's guide advises to leave for both."""

ERRORS = SdkErrors(
    timeout=openai.APITimeoutError,
    connection=openai.APIConnectionError,
    status=openai.APIStatusError,
    base=openai.OpenAIError,
)

quiet("openai")


def openai_client(
    api_key: str, *, timeout_seconds: float, transport: httpx2.AsyncBaseTransport | None = None
) -> openai.AsyncOpenAI:
    with without_variables("OPENAI_"):
        return openai.AsyncOpenAI(
            api_key=api_key,
            base_url=BASE_URL,
            max_retries=0,
            timeout=timeout_seconds,
            http_client=openai.DefaultAsyncHttpxClient(
                **client_options(timeout_seconds, transport)
            ),
        )


class OpenAIChatModel:
    def __init__(
        self,
        client: openai.AsyncOpenAI,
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
        request: dict[str, Any] = {
            "model": self._model,
            "input": [item for message in messages for item in _items(message)],
            "max_output_tokens": MAX_OUTPUT_TOKENS,
            "reasoning": {"effort": self._effort},
            "store": False,
        }
        if tools:
            request["tools"] = [
                {
                    "type": "function",
                    "name": tool.name,
                    "description": tool.description,
                    "parameters": tool.parameters,
                    # Strict mode has no optional arguments. The caller checks every call (AD-08).
                    "strict": False,
                }
                for tool in tools
            ]
        if output_schema is not None:
            request["text"] = {
                "format": {
                    "type": "json_schema",
                    "name": "answer",
                    "schema": output_schema,
                    "strict": True,
                }
            }

        async def send() -> Response:
            response: Response = await self._client.responses.create(**request)
            return response

        answer = await call(
            self._retrier, send, model=self._model, expected=Response, errors=ERRORS
        )
        response = answer.body
        usage = self._usage(response, purpose, answer.attempts, answer.latency_ms)
        log_usage(usage, "chat")
        # Before the content: an answer that stopped halfway can hold half a call.
        if response.status != "completed":
            raise self._stopped(response, usage)

        texts: list[str] = []
        calls: list[ToolCall] = []
        for item in response.output:
            if item.type == "message":
                for part in item.content:
                    if part.type == "refusal":
                        raise self._error(ModelRejectedError, "declined to answer", usage)
                    texts.append(part.text)
            elif item.type == "function_call":
                calls.append(
                    ToolCall(item.name, self._arguments(item.arguments, usage), item.call_id)
                )
        return ChatResult(
            "".join(texts),
            tuple(calls),
            usage,
            replay=tuple(item.to_dict(mode="json") for item in response.output),
        )

    def _arguments(self, text: str, usage: Usage) -> JsonObject:
        try:
            arguments = json.loads(text)
        except json.JSONDecodeError:
            arguments = None
        if not isinstance(arguments, dict):
            raise self._error(ModelOutputError, "a tool call is malformed", usage)
        return arguments

    def _usage(self, response: Response, purpose: str, attempts: int, latency_ms: float) -> Usage:
        counts = response.usage
        read = counts.input_tokens if counts else 0
        output = counts.output_tokens if counts else 0
        # Older models' answers leave some of the details out.
        details = counts.input_tokens_details if counts else None
        cached = getattr(details, "cached_tokens", None) or 0
        written = getattr(details, "cache_write_tokens", None) or 0
        return Usage(
            provider=PROVIDER,
            model=self._model,
            purpose=purpose,
            input_tokens=read,
            output_tokens=output,
            latency_ms=latency_ms,
            attempts=attempts,
            cost=self._prices.cost(
                # OpenAI's input_tokens includes the cache's.
                input=max(0, read - cached - written),
                output=output,
                cached=cached,
                written=written,
            ),
        )

    def _stopped(self, response: Response, usage: Usage) -> ModelError:
        if response.status == "failed":
            return self._error(ModelUnavailableError, "failed to answer", usage)
        details = response.incomplete_details
        reason = details.reason if details else None
        if reason == "content_filter":
            return self._error(ModelRejectedError, "declined to answer", usage)
        if reason == "max_output_tokens":
            return self._error(
                ModelOutputError, "reached its output limit before it finished", usage
            )
        return self._error(ModelOutputError, "stopped before it finished", usage)

    def _error(self, kind: type[ModelError], reason: str, usage: Usage) -> ModelError:
        return kind(
            reason, provider=PROVIDER, model=self._model, attempts=usage.attempts, usage=usage
        )


def _items(message: Message) -> list[JsonObject]:
    if message.role == "tool":
        return [
            {
                "type": "function_call_output",
                "call_id": message.tool_call_id,
                "output": message.content,
            }
        ]
    if message.replay:
        # Reasoning included: the API wants every item back, in its order.
        return list(message.replay)
    items: list[JsonObject] = []
    if message.content or not message.tool_calls:
        items.append({"role": message.role, "content": message.content})
    return items + [
        {
            "type": "function_call",
            "call_id": call.id,
            "name": call.name,
            "arguments": json.dumps(call.arguments, ensure_ascii=False),
        }
        for call in message.tool_calls
    ]


class OpenAIEmbedder:
    """Asks for vectors of the size that the service stores: the text-embedding-3 models can give
    them."""

    def __init__(
        self,
        client: openai.AsyncOpenAI,
        retrier: Retrier,
        *,
        model: str,
        dimensions: int,
        prices: Prices,
    ) -> None:
        self._client = client
        self._retrier = retrier
        self._model = model
        self._dimensions = dimensions
        self._prices = prices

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
        return await self._embed(list(texts), purpose)

    async def embed_query(self, text: str, *, purpose: str) -> EmbeddingResult:
        return await self._embed([text], purpose)

    async def _embed(self, texts: list[str], purpose: str) -> EmbeddingResult:
        if not texts:
            return EmbeddingResult((), Usage(PROVIDER, self._model, purpose, 0, 0, 0.0, 0))

        async def send() -> CreateEmbeddingResponse:
            return await self._client.embeddings.create(
                model=self._model,
                input=texts,
                dimensions=self._dimensions,
                encoding_format="float",
            )

        answer = await call(
            self._retrier,
            send,
            model=self._model,
            expected=CreateEmbeddingResponse,
            errors=ERRORS,
        )
        counts: Any = answer.body.usage
        tokens: int = counts.prompt_tokens if counts else 0
        usage = Usage(
            provider=PROVIDER,
            model=self._model,
            purpose=purpose,
            input_tokens=tokens,
            output_tokens=0,
            latency_ms=answer.latency_ms,
            attempts=answer.attempts,
            cost=self._prices.cost(input=tokens, output=0),
        )
        log_usage(usage, "embed")
        found = sorted(answer.body.data or [], key=lambda item: item.index)
        vectors = tuple(tuple(float(x) for x in item.embedding) for item in found)
        if [item.index for item in found] != list(range(len(texts))) or any(
            len(vector) != self._dimensions for vector in vectors
        ):
            raise ModelOutputError(
                f"the answer does not have one vector of {self._dimensions} numbers per text",
                provider=PROVIDER,
                model=self._model,
                attempts=answer.attempts,
                usage=usage,
            )
        return EmbeddingResult(vectors, usage)
