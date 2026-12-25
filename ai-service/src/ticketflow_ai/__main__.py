"""Start the service: `uv run ticketflow-ai`, or `python -m ticketflow_ai`."""

import ipaddress
import logging
import sys

import uvicorn
from pydantic import ValidationError

from .app import create_app
from .ingestion.loop import run_with_database
from .logs import configure_logging
from .settings import Settings, describe_errors

logger = logging.getLogger("ticketflow_ai")


def uvicorn_config(settings: Settings) -> uvicorn.Config:
    return uvicorn.Config(
        create_app(settings),
        host=settings.host,
        port=settings.port,
        # configure_logging has already set up the JSON logs.
        log_config=None,
        # Uvicorn's access lines include the query string. RequestContextMiddleware logs requests.
        access_log=False,
        server_header=False,
    )


def is_loopback(host: str) -> bool:
    if host == "localhost":
        return True
    try:
        return ipaddress.ip_address(host).is_loopback
    except ValueError:
        return False


def main() -> None:
    try:
        settings = Settings()
    except ValidationError as error:
        sys.stderr.write(describe_errors(error) + "\n")
        raise SystemExit(2) from None

    configure_logging(settings.log_level)
    if not is_loopback(settings.host):
        logger.warning(
            "Listening on %s, which is not a loopback address. Only the TicketFlow API should be "
            "able to reach this service.",
            settings.host,
        )
    try:
        # Not Server.run(): on Windows, the search's database connections need this loop.
        run_with_database(uvicorn.Server(uvicorn_config(settings)).serve())
    except KeyboardInterrupt:
        logger.info("AI service stopped")


if __name__ == "__main__":
    main()
