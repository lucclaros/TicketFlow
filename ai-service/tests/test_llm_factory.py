import asyncio

import httpx2
from pydantic import HttpUrl

from ticketflow_ai.llm import EMBEDDING_DIMENSIONS, build_models, ollama_client
from ticketflow_ai.llm.fake import FakeChatModel, HashingEmbedder
from ticketflow_ai.llm.ollama import OllamaChatModel, OllamaEmbedder
from ticketflow_ai.settings import ModelSettings


def test_the_fake_providers_are_the_default() -> None:
    settings = ModelSettings(_env_file=None)

    async def build() -> None:
        async with ollama_client(settings) as client:
            models = build_models(settings, client)
            assert isinstance(models.chat, FakeChatModel)
            assert isinstance(models.embedder, HashingEmbedder)
            assert models.embedder.dimensions == EMBEDDING_DIMENSIONS == 768

    asyncio.run(build())


def test_the_ollama_providers_follow_the_settings() -> None:
    settings = ModelSettings(
        _env_file=None,
        chat_provider="ollama",
        embedding_provider="ollama",
        chat_model="small-chat:1b",
        embedding_model="nomic-embed-text",
        chat_think=True,
    )

    async def build() -> None:
        async with ollama_client(settings) as client:
            models = build_models(settings, client)
            assert isinstance(models.chat, OllamaChatModel)
            assert isinstance(models.embedder, OllamaEmbedder)
            assert (models.chat.provider, models.chat.model) == ("ollama", "small-chat:1b")
            assert isinstance(models.chat, OllamaChatModel)
            assert models.chat.think is True
            assert models.embedder.model == "nomic-embed-text"
            assert models.embedder.dimensions == 768

    asyncio.run(build())


def test_the_ollama_client_uses_the_settings_and_ignores_proxy_variables() -> None:
    settings = ModelSettings(
        _env_file=None, ollama_url=HttpUrl("http://127.0.0.1:12345"), model_timeout_seconds=7.5
    )
    seen: list[httpx2.Request] = []

    def handle(request: httpx2.Request) -> httpx2.Response:
        seen.append(request)
        return httpx2.Response(200, json={"version": "test"})

    async def request() -> None:
        async with ollama_client(settings, transport=httpx2.MockTransport(handle)) as client:
            assert client.trust_env is False
            await client.get("/api/version")

    asyncio.run(request())

    [sent] = seen
    assert str(sent.url) == "http://127.0.0.1:12345/api/version"
    assert set(sent.extensions["timeout"].values()) == {7.5}
