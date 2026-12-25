"""The chat model and the embedder that the settings choose (AD-09)."""

from collections.abc import AsyncIterator
from contextlib import AsyncExitStack, asynccontextmanager
from dataclasses import dataclass
from typing import Any

import httpx2
from pydantic import SecretStr

from ..logs import register_secret
from ..settings import ModelSettings
from .base import ChatModel, Embedder
from .calls import JsonClient, Retrier, RetryPolicy
from .fake import FakeChatModel, HashingEmbedder
from .ollama import PROVIDER as OLLAMA
from .ollama import OllamaChatModel, OllamaEmbedder
from .types import Prices

type Stack = AsyncExitStack[Any]

EMBEDDING_DIMENSIONS = 768
"""The size of every vector the service stores (AD-10): nomic-embed-text's, and the fake's."""


@dataclass(frozen=True, slots=True)
class Models:
    chat: ChatModel
    embedder: Embedder


def ollama_client(
    settings: ModelSettings, *, transport: httpx2.AsyncBaseTransport | None = None
) -> httpx2.AsyncClient:
    """An HTTP client for Ollama that ignores proxy and credential settings from the environment.
    Tests pass a transport that plays Ollama."""
    return httpx2.AsyncClient(
        base_url=str(settings.ollama_url),
        timeout=settings.model_timeout_seconds,
        trust_env=False,
        transport=transport,
    )


def ollama_calls(settings: ModelSettings, client: httpx2.AsyncClient) -> JsonClient:
    return JsonClient(
        client,
        provider=OLLAMA,
        timeout_seconds=settings.model_timeout_seconds,
        policy=RetryPolicy(max_attempts=settings.model_max_attempts),
    )


@asynccontextmanager
async def open_models(
    settings: ModelSettings,
    *,
    ollama_transport: httpx2.AsyncBaseTransport | None = None,
    paid_transport: httpx2.AsyncBaseTransport | None = None,
) -> AsyncIterator[Models]:
    """The models of the settings, with their HTTP clients open. Tests pass transports that play the
    providers."""
    async with AsyncExitStack() as stack:
        yield Models(
            chat=await _chat(settings, stack, ollama_transport, paid_transport),
            embedder=await _embedder(settings, stack, ollama_transport, paid_transport),
        )


@asynccontextmanager
async def open_embedder(settings: ModelSettings) -> AsyncIterator[Embedder]:
    """The embedder alone, for a process that has no use for the chat model or its key."""
    async with AsyncExitStack() as stack:
        yield await _embedder(settings, stack, None, None)


async def _chat(
    settings: ModelSettings,
    stack: Stack,
    ollama_transport: httpx2.AsyncBaseTransport | None,
    paid_transport: httpx2.AsyncBaseTransport | None,
) -> ChatModel:
    match settings.chat_provider:
        case "fake":
            return FakeChatModel()
        case "ollama":
            client = await stack.enter_async_context(
                ollama_client(settings, transport=ollama_transport)
            )
            return OllamaChatModel(
                ollama_calls(settings, client),
                model=settings.chat_model,
                keep_alive_seconds=settings.model_keep_alive_seconds,
                think=settings.chat_think,
            )
        case "anthropic":
            # Imported here, as OpenAI's: an SDK takes a while to load, and most settings need none.
            from .anthropic_chat import AnthropicChatModel, anthropic_client

            return AnthropicChatModel(
                await stack.enter_async_context(
                    anthropic_client(
                        _key(settings.anthropic_api_key),
                        timeout_seconds=settings.model_timeout_seconds,
                        transport=paid_transport,
                    )
                ),
                _retrier("anthropic", settings),
                model=settings.chat_model,
                effort=settings.chat_effort,
                prices=_chat_prices(settings),
            )
        case "openai":
            from .openai_models import OpenAIChatModel, openai_client

            return OpenAIChatModel(
                await stack.enter_async_context(
                    openai_client(
                        _key(settings.openai_api_key),
                        timeout_seconds=settings.model_timeout_seconds,
                        transport=paid_transport,
                    )
                ),
                _retrier("openai", settings),
                model=settings.chat_model,
                effort=settings.chat_effort,
                prices=_chat_prices(settings),
            )


async def _embedder(
    settings: ModelSettings,
    stack: Stack,
    ollama_transport: httpx2.AsyncBaseTransport | None,
    paid_transport: httpx2.AsyncBaseTransport | None,
) -> Embedder:
    match settings.embedding_provider:
        case "fake":
            return HashingEmbedder(EMBEDDING_DIMENSIONS)
        case "ollama":
            client = await stack.enter_async_context(
                ollama_client(settings, transport=ollama_transport)
            )
            return OllamaEmbedder(
                ollama_calls(settings, client),
                model=settings.embedding_model,
                dimensions=EMBEDDING_DIMENSIONS,
                keep_alive_seconds=settings.model_keep_alive_seconds,
            )
        case "openai":
            from .openai_models import OpenAIEmbedder, openai_client

            return OpenAIEmbedder(
                await stack.enter_async_context(
                    openai_client(
                        _key(settings.openai_api_key),
                        timeout_seconds=settings.model_timeout_seconds,
                        transport=paid_transport,
                    )
                ),
                _retrier("openai", settings),
                model=settings.embedding_model,
                dimensions=EMBEDDING_DIMENSIONS,
                prices=Prices(_required(settings.embedding_input_price)),
            )


def _retrier(provider: str, settings: ModelSettings) -> Retrier:
    return Retrier(provider, RetryPolicy(max_attempts=settings.model_max_attempts))


def _required[T](value: T | None) -> T:
    if value is None:
        raise ValueError("The settings of a paid provider are incomplete.")
    return value


def _key(value: SecretStr | None) -> str:
    key = _required(value).get_secret_value().strip()
    register_secret(key)
    return key


def _chat_prices(settings: ModelSettings) -> Prices:
    return Prices(
        input=_required(settings.chat_input_price),
        output=_required(settings.chat_output_price),
        cached_input=settings.chat_cached_input_price,
        cache_write=settings.chat_cache_write_price,
    )
