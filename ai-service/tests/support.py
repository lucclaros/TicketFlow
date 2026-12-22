"""Values and helpers shared by the tests. Every key and token here is a fake value."""

import io
import json
from pathlib import Path
from typing import Any

from pydantic import SecretStr

from ticketflow_ai.settings import Settings

SERVICE_KEY = "test-service-key-0123456789-abcdefghij"
WRONG_KEY = "wrong-service-key-0123456789-abcdefghij"
AUTHORIZATION = {"Authorization": f"Bearer {SERVICE_KEY}"}

ENV_EXAMPLE = Path(__file__).resolve().parents[1] / ".env.example"


def make_settings(**values: Any) -> Settings:
    """Settings from these values and the defaults. The autouse fixture clears the environment."""
    return Settings(_env_file=None, service_key=SecretStr(SERVICE_KEY), **values)


def log_entries(output: io.StringIO) -> list[dict[str, Any]]:
    """Every captured line, parsed: this fails if a line is not JSON."""
    return [json.loads(line) for line in output.getvalue().splitlines()]
