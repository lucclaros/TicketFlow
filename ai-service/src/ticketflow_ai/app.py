"""The FastAPI application."""

from fastapi import FastAPI

from . import __version__
from .errors import add_exception_handlers
from .logs import register_secret
from .request_context import RequestContextMiddleware
from .routes import health, service
from .security import ServiceKeyMiddleware
from .settings import Settings


def create_app(settings: Settings) -> FastAPI:
    """Build the application for these settings. Tests build one per case."""
    service_key = settings.service_key.get_secret_value()
    register_secret(service_key)

    app = FastAPI(
        title="TicketFlow AI service",
        version=__version__,
        openapi_url="/openapi.json" if settings.docs_enabled else None,
        docs_url="/docs" if settings.docs_enabled else None,
        redoc_url=None,
    )
    app.state.settings = settings
    add_exception_handlers(app)
    app.include_router(health.router)
    app.include_router(service.router)

    # The middleware added last runs first: the request has its ID before the key is checked, so
    # 401 answers carry it and are logged like any other request.
    app.add_middleware(ServiceKeyMiddleware, service_key=service_key)
    app.add_middleware(RequestContextMiddleware)
    return app
