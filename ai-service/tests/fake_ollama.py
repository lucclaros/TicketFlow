"""Ollama's HTTP API, played through httpx2.MockTransport. Nothing leaves the process."""

import asyncio
import json
from collections.abc import Awaitable, Callable
from dataclasses import dataclass
from typing import Any

import httpx2

from ticketflow_ai.llm.calls import JsonClient, RetryPolicy

BASE_URL = "http://ollama.test"

Route = Callable[[dict[str, Any]], httpx2.Response]


@dataclass(frozen=True)
class Sent:
    method: str
    path: str
    body: dict[str, Any] | None


class FakeOllama:
    """Answers each path with its route, called with the request's JSON body, and records every
    request. A path without a route gets a 404, as an unknown Ollama endpoint does."""

    def __init__(self, routes: dict[str, Route] | None = None) -> None:
        self.routes = dict(routes or {})
        self.sent: list[Sent] = []

    def handle(self, request: httpx2.Request) -> httpx2.Response:
        body = json.loads(request.content) if request.content else None
        self.sent.append(Sent(request.method, request.url.path, body))
        route = self.routes.get(request.url.path)
        if route is None:
            return httpx2.Response(404, json={"error": "not found"})
        return route(body or {})

    def transport(self) -> httpx2.MockTransport:
        return httpx2.MockTransport(self.handle)

    def bodies(self, path: str) -> list[dict[str, Any]]:
        return [sent.body for sent in self.sent if sent.path == path and sent.body is not None]

    def paths(self) -> list[str]:
        return [sent.path for sent in self.sent]


async def no_sleep(seconds: float) -> None:
    return None


def run_with[T](
    fake: FakeOllama,
    work: Callable[[JsonClient], Awaitable[T]],
    *,
    policy: RetryPolicy | None = None,
) -> T:
    """Runs `work` with a JsonClient whose requests go to the fake."""

    async def run() -> T:
        async with httpx2.AsyncClient(transport=fake.transport(), base_url=BASE_URL) as client:
            calls = JsonClient(
                client,
                provider="ollama",
                timeout_seconds=5.0,
                policy=policy or RetryPolicy(),
                sleep=no_sleep,
            )
            return await work(calls)

    return asyncio.run(run())


def chat_route(
    message: dict[str, Any] | None, *, prompt_tokens: int = 21, output_tokens: int = 7
) -> Route:
    """An /api/chat answer with this message and these token counts."""

    def route(body: dict[str, Any]) -> httpx2.Response:
        return httpx2.Response(
            200,
            json={
                "model": body.get("model"),
                "message": message,
                "done": True,
                "prompt_eval_count": prompt_tokens,
                "eval_count": output_tokens,
            },
        )

    return route


def embed_route(dimensions: int = 768, *, count: int | None = None) -> Route:
    """An /api/embed answer: one vector per input, unless `count` says otherwise."""

    def route(body: dict[str, Any]) -> httpx2.Response:
        vectors = len(body.get("input", [])) if count is None else count
        return httpx2.Response(
            200,
            json={
                "model": body.get("model"),
                "embeddings": [[0.5] * dimensions for _ in range(vectors)],
                "prompt_eval_count": 9,
            },
        )

    return route
