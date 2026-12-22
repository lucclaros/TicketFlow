import io
import logging
import os
from collections.abc import Iterator
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from ticketflow_ai.app import create_app
from ticketflow_ai.logs import QUIET_LOGGERS, JsonFormatter
from ticketflow_ai.settings import Settings

from .support import make_settings, preserved_logging


@pytest.fixture(autouse=True)
def _isolated_environment(monkeypatch: pytest.MonkeyPatch, tmp_path: Path) -> None:
    """No test sees the developer's TICKETFLOW_AI_* variables or reads their .env file."""
    for name in list(os.environ):
        if name.upper().startswith("TICKETFLOW_AI_"):
            monkeypatch.delenv(name)
    monkeypatch.chdir(tmp_path)


@pytest.fixture
def settings() -> Settings:
    return make_settings()


@pytest.fixture
def client(settings: Settings) -> Iterator[TestClient]:
    with TestClient(create_app(settings)) as test_client:
        yield test_client


@pytest.fixture
def restored_logging() -> Iterator[None]:
    """For tests that call configure_logging: the tests after them see the loggers unchanged."""
    with preserved_logging():
        yield


@pytest.fixture
def log_output() -> Iterator[io.StringIO]:
    """Everything logged during the test, formatted and filtered as configure_logging does.

    That includes the test client's own request lines (httpx2), which configure_logging quiets.
    """
    output = io.StringIO()
    handler = logging.StreamHandler(output)
    handler.setFormatter(JsonFormatter())
    root = logging.getLogger()
    level = root.level
    quiet_levels = {name: logging.getLogger(name).level for name in QUIET_LOGGERS}
    root.addHandler(handler)
    root.setLevel(logging.DEBUG)
    for name in QUIET_LOGGERS:
        logging.getLogger(name).setLevel(logging.WARNING)
    yield output
    root.removeHandler(handler)
    root.setLevel(level)
    for name, quiet_level in quiet_levels.items():
        logging.getLogger(name).setLevel(quiet_level)
