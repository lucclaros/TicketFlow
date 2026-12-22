"""The chat model and the embedder that the settings choose (AD-09)."""

from dataclasses import dataclass

import httpx2

from ..settings import ModelSettings
from .base import ChatModel, Embedder
from .calls import JsonClient, RetryPolicy
from .fake import FakeChatModel, HashingEmbedder
from .ollama import PROVIDER as OLLAMA
from .ollama import OllamaChatModel, OllamaEmbedder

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


def build_models(settings: ModelSettings, client: httpx2.AsyncClient) -> Models:
    calls = ollama_calls(settings, client)
    chat: ChatModel = (
        FakeChatModel()
        if settings.chat_provider == "fake"
        else OllamaChatModel(
            calls,
            model=settings.chat_model,
            keep_alive_seconds=settings.model_keep_alive_seconds,
            think=settings.chat_think,
        )
    )
    embedder: Embedder = (
        HashingEmbedder(EMBEDDING_DIMENSIONS)
        if settings.embedding_provider == "fake"
        else OllamaEmbedder(
            calls,
            model=settings.embedding_model,
            dimensions=EMBEDDING_DIMENSIONS,
            keep_alive_seconds=settings.model_keep_alive_seconds,
        )
    )
    return Models(chat, embedder)
