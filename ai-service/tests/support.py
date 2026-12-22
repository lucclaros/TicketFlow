"""Values and helpers shared by the tests. Every key and token here is a fake value."""

import io
import json
import logging
from collections.abc import Iterator
from contextlib import contextmanager
from pathlib import Path
from typing import Any

from pydantic import SecretStr

from ticketflow_ai.logs import QUIET_LOGGERS, UVICORN_LOGGERS
from ticketflow_ai.settings import Settings

SERVICE_KEY = "test-service-key-0123456789-abcdefghij"
WRONG_KEY = "wrong-service-key-0123456789-abcdefghij"
AUTHORIZATION = {"Authorization": f"Bearer {SERVICE_KEY}"}

ENV_EXAMPLE = Path(__file__).resolve().parents[1] / ".env.example"


def make_settings(**values: Any) -> Settings:
    """Settings from these values and the defaults. The autouse fixture clears the environment."""
    return Settings(_env_file=None, service_key=SecretStr(SERVICE_KEY), **values)


@contextmanager
def preserved_logging() -> Iterator[None]:
    """Puts back every logger setting that configure_logging changes, whatever happens inside."""
    root = logging.getLogger()
    root_handlers, root_level = root.handlers[:], root.level
    uvicorn = {
        name: (logging.getLogger(name).handlers[:], logging.getLogger(name).propagate)
        for name in UVICORN_LOGGERS
    }
    quiet = {name: logging.getLogger(name).level for name in QUIET_LOGGERS}
    try:
        yield
    finally:
        root.handlers = root_handlers
        root.setLevel(root_level)
        for name, (handlers, propagate) in uvicorn.items():
            logger = logging.getLogger(name)
            logger.handlers = handlers
            logger.propagate = propagate
        for name, level in quiet.items():
            logging.getLogger(name).setLevel(level)


def log_entries(output: io.StringIO) -> list[dict[str, Any]]:
    """Every captured line, parsed: this fails if a line is not JSON."""
    return [json.loads(line) for line in output.getvalue().splitlines()]
