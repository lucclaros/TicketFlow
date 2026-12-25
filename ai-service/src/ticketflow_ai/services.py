"""What the routes share while the service runs: the models, and the clients it keeps open."""

from collections.abc import AsyncIterator
from contextlib import AsyncExitStack, asynccontextmanager
from dataclasses import dataclass

import httpx2

from .api_client import api_client
from .database import open_pool
from .llm.base import ChatModel, Embedder
from .llm.factory import open_models
from .retrieval import Retriever
from .settings import Settings


@dataclass(frozen=True, slots=True)
class Services:
    chat: ChatModel
    embedder: Embedder
    api: httpx2.AsyncClient
    """For the TicketFlow API. Each run adds its own token to its requests."""
    retriever: Retriever | None
    """None without TICKETFLOW_AI_DATABASE_URL: the service then answers everything else."""


@dataclass(frozen=True, slots=True)
class Overrides:
    """What tests put in place of the real providers: nothing leaves the process."""

    chat: ChatModel | None = None
    embedder: Embedder | None = None
    retriever: Retriever | None = None
    api_transport: httpx2.AsyncBaseTransport | None = None
    ollama_transport: httpx2.AsyncBaseTransport | None = None
    paid_transport: httpx2.AsyncBaseTransport | None = None


@asynccontextmanager
async def open_services(settings: Settings, overrides: Overrides) -> AsyncIterator[Services]:
    """Opens the clients when the service starts, and closes them when it stops."""
    async with AsyncExitStack() as stack:
        models = await stack.enter_async_context(
            open_models(
                settings,
                ollama_transport=overrides.ollama_transport,
                paid_transport=overrides.paid_transport,
            )
        )
        api = await stack.enter_async_context(
            api_client(settings, transport=overrides.api_transport)
        )
        embedder = overrides.embedder if overrides.embedder is not None else models.embedder
        retriever = overrides.retriever
        if retriever is None and settings.database_url is not None:
            pool = await open_pool(
                settings.database_url.get_secret_value(), max_size=4, command_timeout=10.0
            )
            stack.push_async_callback(pool.close)
            retriever = Retriever(pool, embedder, min_similarity=settings.effective_min_similarity)
        yield Services(
            chat=overrides.chat if overrides.chat is not None else models.chat,
            embedder=embedder,
            api=api,
            retriever=retriever,
        )
