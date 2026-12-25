"""JSON calls to a model provider, with a timeout and retries, and one log line per call (AD-09)."""

import asyncio
import json
import logging
import random
import time
from collections.abc import Awaitable, Callable
from dataclasses import dataclass
from typing import Any

import httpx2

from .errors import (
    ModelInputTooLongError,
    ModelOutputError,
    ModelRejectedError,
    ModelTimeoutError,
    ModelUnavailableError,
)
from .types import JsonObject, Usage

logger = logging.getLogger("ticketflow_ai.llm")

Sleep = Callable[[float], Awaitable[None]]


@dataclass(frozen=True, slots=True)
class RetryPolicy:
    """Retries timeouts, 429 and 5xx answers only, with exponential backoff and full jitter."""

    max_attempts: int = 3
    base_delay: float = 0.5
    max_delay: float = 8.0

    def delay(self, retry: int, jitter: Callable[[], float]) -> float:
        """The wait before retry `retry`, counted from 1: up to base * 2^(retry - 1), capped."""
        return min(self.max_delay, self.base_delay * 2 ** (retry - 1)) * jitter()


@dataclass(frozen=True, slots=True)
class JsonAnswer:
    body: JsonObject
    attempts: int
    latency_ms: float


class JsonClient:
    """Sends JSON to one provider and returns the JSON object it answers.

    Connection errors are not retried: a provider that is not running stays down. Neither are other
    4xx answers, which the same request would get again.
    """

    def __init__(
        self,
        client: httpx2.AsyncClient,
        *,
        provider: str,
        timeout_seconds: float,
        policy: RetryPolicy,
        sleep: Sleep = asyncio.sleep,
        jitter: Callable[[], float] = random.random,
        clock: Callable[[], float] = time.perf_counter,
    ) -> None:
        self._client = client
        self.provider = provider
        self._timeout = timeout_seconds
        self._policy = policy
        self._sleep = sleep
        self._jitter = jitter
        self._clock = clock

    async def get(self, path: str, *, model: str = "") -> JsonObject:
        """A single attempt, for the provider's own information endpoints."""
        try:
            response = await self._client.get(path, timeout=self._timeout)
        except httpx2.TimeoutException:
            raise ModelTimeoutError("timed out", provider=self.provider, model=model) from None
        except httpx2.TransportError as error:
            raise self._unreachable(error, model, 1) from None
        if not response.is_success:
            status = response.status_code
            kind = ModelUnavailableError if _retryable(status) else ModelRejectedError
            raise kind(f"answered {status}", provider=self.provider, model=model)
        return self._object(response, model, 1)

    async def post(self, path: str, payload: JsonObject, *, model: str) -> JsonAnswer:
        started = self._clock()
        attempts = self._policy.max_attempts
        for attempt in range(1, attempts + 1):
            retry_after: float | None = None
            try:
                response = await self._client.post(path, json=payload, timeout=self._timeout)
            except httpx2.TimeoutException:
                if attempt == attempts:
                    raise ModelTimeoutError(
                        f"timed out {attempt} times",
                        provider=self.provider,
                        model=model,
                        attempts=attempt,
                    ) from None
                reason = "timeout"
            except httpx2.TransportError as error:
                raise self._unreachable(error, model, attempt) from None
            else:
                status = response.status_code
                if response.is_success:
                    body = self._object(response, model, attempt)
                    return JsonAnswer(body, attempt, (self._clock() - started) * 1000)
                if _too_long(response):
                    raise ModelInputTooLongError(
                        "refused a text longer than its context",
                        provider=self.provider,
                        model=model,
                        attempts=attempt,
                    )
                if not _retryable(status):
                    raise ModelRejectedError(
                        f"answered {status}", provider=self.provider, model=model, attempts=attempt
                    )
                if attempt == attempts:
                    raise ModelUnavailableError(
                        f"answered {status} {attempt} times",
                        provider=self.provider,
                        model=model,
                        attempts=attempt,
                    )
                reason = str(status)
                retry_after = _retry_after(response)

            delay = self._policy.delay(attempt, self._jitter)
            if retry_after is not None:
                delay = min(self._policy.max_delay, max(delay, retry_after))
            logger.warning(
                "Model call retried",
                extra={
                    "provider": self.provider,
                    "model": model,
                    "attempt": attempt,
                    "reason": reason,
                    "delaySeconds": round(delay, 3),
                },
            )
            await self._sleep(delay)
        raise AssertionError("unreachable")  # pragma: no cover

    def _unreachable(self, error: Exception, model: str, attempts: int) -> ModelUnavailableError:
        return ModelUnavailableError(
            f"could not be reached ({type(error).__name__})",
            provider=self.provider,
            model=model,
            attempts=attempts,
        )

    def _object(self, response: httpx2.Response, model: str, attempts: int) -> JsonObject:
        try:
            body: Any = response.json()
        except (json.JSONDecodeError, UnicodeDecodeError):
            body = None
        if not isinstance(body, dict):
            raise ModelOutputError(
                "answered something other than a JSON object",
                provider=self.provider,
                model=model,
                attempts=attempts,
            )
        return body


def _retryable(status: int) -> bool:
    return status == 429 or status >= 500


def _too_long(response: httpx2.Response) -> bool:
    """Whether a 400 is Ollama's refusal of a text longer than the context. Its words depend on the
    call: "exceeds the available context size", "is longer than the context length", or "exceeds
    the context length" for embeddings."""
    if response.status_code != 400:
        return False
    text = response.text.casefold()
    return "context" in text and ("exceeds" in text or "longer than" in text)


def _retry_after(response: httpx2.Response) -> float | None:
    """The provider's own wait, when it gives one in seconds."""
    value = response.headers.get("retry-after", "")
    try:
        seconds = float(value)
    except ValueError:
        return None
    return seconds if seconds >= 0 else None


def log_usage(usage: Usage, operation: str) -> None:
    """One line per call, with what it cost and never what it said."""
    logger.info(
        "Model call",
        extra={
            "provider": usage.provider,
            "model": usage.model,
            "operation": operation,
            "purpose": usage.purpose,
            "inputTokens": usage.input_tokens,
            "outputTokens": usage.output_tokens,
            "latencyMs": round(usage.latency_ms, 1),
            "attempts": usage.attempts,
            "cost": str(usage.cost),
        },
    )
