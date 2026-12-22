"""What the routes share while the service runs: the chat model, and the clients it keeps open."""

from collections.abc import AsyncIterator
from contextlib import AsyncExitStack, asynccontextmanager
from dataclasses import dataclass

import httpx2

from .api_client import api_client
from .llm.base import ChatModel
from .llm.factory import build_models, ollama_client
from .settings import Settings


@dataclass(frozen=True, slots=True)
class Services:
    chat: ChatModel
    api: httpx2.AsyncClient
    """For the TicketFlow API. Each run adds its own token to its requests."""


@dataclass(frozen=True, slots=True)
class Overrides:
    """What tests put in place of the real providers: nothing leaves the process."""

    chat: ChatModel | None = None
    api_transport: httpx2.AsyncBaseTransport | None = None
    ollama_transport: httpx2.AsyncBaseTransport | None = None


@asynccontextmanager
async def open_services(settings: Settings, overrides: Overrides) -> AsyncIterator[Services]:
    """Opens the clients when the service starts, and closes them when it stops."""
    async with AsyncExitStack() as stack:
        ollama = await stack.enter_async_context(
            ollama_client(settings, transport=overrides.ollama_transport)
        )
        api = await stack.enter_async_context(
            api_client(settings, transport=overrides.api_transport)
        )
        chat = overrides.chat if overrides.chat is not None else build_models(settings, ollama).chat
        yield Services(chat=chat, api=api)
