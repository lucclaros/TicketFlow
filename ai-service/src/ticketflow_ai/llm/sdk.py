"""What the adapters over the official SDKs share: one timeout, the project's retries, and the SDK's
errors as the project's own (AD-09).

The SDKs' own retries are off, so that `attempts` counts every request. Their debug lines hold whole
requests, ticket text included, so those stay off whatever the log level is.
"""

import logging
import os
from collections.abc import Awaitable, Callable, Iterator
from contextlib import contextmanager
from dataclasses import dataclass
from typing import Any

import httpx2

from .calls import TIMEOUT, Answer, Retrier, RetryableError, is_retryable, retry_after
from .errors import (
    ModelInputTooLongError,
    ModelOutputError,
    ModelRejectedError,
    ModelUnavailableError,
)

CONTEXT_CODES = frozenset({"context_length_exceeded", "request_too_large"})
"""The codes of a refusal for length. A provider's messages can change, so none is read."""


@dataclass(frozen=True, slots=True)
class SdkErrors:
    """The SDK's exceptions. Both providers' SDKs have the same ones, each its own classes."""

    timeout: type[Exception]
    connection: type[Exception]
    status: type[Exception]
    base: type[Exception]


def client_options(
    timeout_seconds: float, transport: httpx2.AsyncBaseTransport | None
) -> dict[str, Any]:
    """For the SDK's own HTTP client. It ignores proxy and credential settings from the environment,
    as Ollama's does, and follows no redirect, which could take the key to another host. Tests pass
    a transport that plays the provider."""
    options: dict[str, Any] = {
        "timeout": timeout_seconds,
        "trust_env": False,
        "follow_redirects": False,
    }
    if transport is not None:
        options["transport"] = transport
    return options


@contextmanager
def without_variables(prefix: str) -> Iterator[None]:
    """Hides the environment's variables with this prefix while an SDK's client is made, the only
    moment when it reads them. Some add headers to every request, or charge it to another
    organization (R-024-1). Nothing else runs meanwhile: making a client awaits nothing."""
    hidden = {name: value for name, value in os.environ.items() if name.startswith(prefix)}
    for name in hidden:
        os.environ.pop(name)
    try:
        yield
    finally:
        os.environ.update(hidden)


def quiet(name: str) -> None:
    """Turns off the SDK's debug lines, also those that its own variable (ANTHROPIC_LOG, OPENAI_LOG)
    turned on when it was imported."""
    logging.getLogger(name).setLevel(logging.WARNING)


async def call[T](
    retrier: Retrier,
    send: Callable[[], Awaitable[T]],
    *,
    model: str,
    expected: type[T],
    errors: SdkErrors,
) -> Answer[T]:
    provider = retrier.provider

    async def attempt() -> T:
        try:
            answer = await send()
        except errors.timeout:
            raise RetryableError(TIMEOUT) from None
        except errors.connection as error:
            cause = type(error.__cause__ or error).__name__
            raise ModelUnavailableError(
                f"could not be reached ({cause})", provider=provider, model=model
            ) from None
        except errors.status as error:
            raise _refused(error, provider, model) from None
        except (errors.base, ValueError):
            raise ModelOutputError(
                "answered something that its SDK cannot read", provider=provider, model=model
            ) from None
        if not isinstance(answer, expected):
            raise ModelOutputError(
                "answered something other than its API's JSON", provider=provider, model=model
            )
        return answer

    return await retrier.run(attempt, model=model)


def _refused(error: Any, provider: str, model: str) -> Exception:
    status: int = error.status_code
    if is_retryable(status):
        return RetryableError(str(status), retry_after=retry_after(error.response))
    if status == 413 or {error.type, getattr(error, "code", None)} & CONTEXT_CODES:
        return ModelInputTooLongError(
            "refused a text longer than its context", provider=provider, model=model
        )
    return ModelRejectedError(f"answered {status}", provider=provider, model=model)
