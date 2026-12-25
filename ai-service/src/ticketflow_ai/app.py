"""The FastAPI application."""

from collections.abc import AsyncIterator
from contextlib import asynccontextmanager

from fastapi import FastAPI

from . import __version__
from .errors import add_exception_handlers
from .logs import register_secret
from .request_context import RequestContextMiddleware
from .routes import embeddings, health, retrieval, runs, service
from .security import ServiceKeyMiddleware
from .services import Overrides, open_services
from .settings import Settings


def create_app(settings: Settings, overrides: Overrides | None = None) -> FastAPI:
    """Build the application for these settings. Tests build one per case, with their overrides."""
    service_key = settings.service_key.get_secret_value()
    register_secret(service_key)

    @asynccontextmanager
    async def lifespan(app: FastAPI) -> AsyncIterator[None]:
        async with open_services(settings, overrides or Overrides()) as services:
            app.state.services = services
            yield

    app = FastAPI(
        title="TicketFlow AI service",
        version=__version__,
        openapi_url="/openapi.json" if settings.docs_enabled else None,
        docs_url="/docs" if settings.docs_enabled else None,
        redoc_url=None,
        lifespan=lifespan,
    )
    app.state.settings = settings
    add_exception_handlers(app)
    app.include_router(health.router)
    app.include_router(service.router)
    app.include_router(runs.router)
    app.include_router(retrieval.router)
    app.include_router(embeddings.router)

    # The middleware added last runs first: the request has its ID before the key is checked, so
    # 401 answers carry it and are logged like any other request.
    app.add_middleware(ServiceKeyMiddleware, service_key=service_key)
    app.add_middleware(RequestContextMiddleware)
    return app
