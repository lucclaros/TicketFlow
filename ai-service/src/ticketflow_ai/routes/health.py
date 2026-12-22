"""GET /health: open, for health checks."""

from typing import Literal

from fastapi import APIRouter
from pydantic import BaseModel

from .. import __version__
from ..settings import Provider
from .dependencies import SettingsDep

router = APIRouter(tags=["health"])


class Providers(BaseModel):
    chat: Provider
    embedding: Provider


class Health(BaseModel):
    status: Literal["ok"]
    version: str
    providers: Providers


@router.get("/health")
def health(settings: SettingsDep) -> Health:
    """The service is up: its version and the configured model providers."""
    return Health(
        status="ok",
        version=__version__,
        providers=Providers(chat=settings.chat_provider, embedding=settings.embedding_provider),
    )
