"""Anthropic's and OpenAI's APIs, played through httpx2.MockTransport under their official SDKs. No
request leaves the process, and the keys are not real."""

import asyncio
import json
from collections.abc import Awaitable, Callable, Iterable
from decimal import Decimal
from typing import Any

import httpx2

from ticketflow_ai.llm import Models, open_models
from ticketflow_ai.settings import ModelSettings

ANTHROPIC_KEY = "not-a-real-key-for-anthropic"
OPENAI_KEY = "not-a-real-key-for-openai"
CLAUDE = "claude-opus-5-6"
GPT = "gpt-6.2-sol"
EMBEDDING = "text-embedding-3-small"

Step = httpx2.Response | Exception


class FakePaid:
    """Answers with its steps, in order, and records the requests."""

    def __init__(self, *steps: Step) -> None:
        self.steps = list(steps)
        self.requests: list[httpx2.Request] = []

    def handle(self, request: httpx2.Request) -> httpx2.Response:
        self.requests.append(request)
        step = self.steps.pop(0)
        if isinstance(step, Exception):
            raise step
        return step

    def transport(self) -> httpx2.MockTransport:
        return httpx2.MockTransport(self.handle)

    @property
    def bodies(self) -> list[dict[str, Any]]:
        return [json.loads(request.content) for request in self.requests]


def paid_values(provider: str, **values: Any) -> dict[str, Any]:
    """The settings of a paid provider for chat, and of OpenAI for embeddings."""
    return {
        "chat_provider": provider,
        "chat_model": CLAUDE if provider == "anthropic" else GPT,
        "chat_input_price": Decimal(4),
        "chat_output_price": Decimal(20),
        "chat_cached_input_price": Decimal("0.2"),
        "chat_cache_write_price": Decimal(5),
        "embedding_provider": "openai",
        "embedding_model": EMBEDDING,
        "embedding_input_price": Decimal("0.02"),
        "anthropic_api_key": ANTHROPIC_KEY,
        "openai_api_key": OPENAI_KEY,
    } | values


def with_models[T](
    fake: FakePaid,
    work: Callable[[Models], Awaitable[T]],
    *,
    provider: str = "anthropic",
    **values: Any,
) -> T:
    settings = ModelSettings(_env_file=None, **paid_values(provider, **values))

    async def run() -> T:
        async with open_models(settings, paid_transport=fake.transport()) as models:
            return await work(models)

    return asyncio.run(run())


def text_block(text: str) -> dict[str, Any]:
    return {"type": "text", "text": text}


def claude(*blocks: dict[str, Any], stop: str = "end_turn", **usage: Any) -> httpx2.Response:
    return httpx2.Response(
        200,
        json={
            "id": "msg_1",
            "type": "message",
            "role": "assistant",
            "model": CLAUDE,
            "content": list(blocks),
            "stop_reason": stop,
            "stop_sequence": None,
            "usage": {"input_tokens": 1000, "output_tokens": 100} | usage,
        },
    )


def message_item(*parts: dict[str, Any]) -> dict[str, Any]:
    return {
        "type": "message",
        "id": "msg_1",
        "role": "assistant",
        "status": "completed",
        "content": list(parts),
    }


def output_text(text: str) -> dict[str, Any]:
    return {"type": "output_text", "text": text, "annotations": []}


def gpt(
    *items: dict[str, Any],
    status: str = "completed",
    reason: str | None = None,
    cached: int = 0,
    written: int = 0,
) -> httpx2.Response:
    return httpx2.Response(
        200,
        json={
            "id": "resp_1",
            "object": "response",
            "created_at": 1,
            "model": GPT,
            "status": status,
            "incomplete_details": {"reason": reason} if reason else None,
            "output": list(items),
            "usage": {
                "input_tokens": 1000,
                "input_tokens_details": {"cached_tokens": cached, "cache_write_tokens": written},
                "output_tokens": 100,
                "output_tokens_details": {"reasoning_tokens": 60},
                "total_tokens": 1100,
            },
        },
    )


def embeddings(vectors: Iterable[tuple[int, list[float]]], tokens: int = 50) -> httpx2.Response:
    return httpx2.Response(
        200,
        json={
            "object": "list",
            "model": EMBEDDING,
            "data": [
                {"object": "embedding", "index": index, "embedding": vector}
                for index, vector in vectors
            ],
            "usage": {"prompt_tokens": tokens, "total_tokens": tokens},
        },
    )
