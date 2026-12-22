"""Settings, read from TICKETFLOW_AI_* environment variables and from an optional .env file."""

from typing import Literal

from pydantic import Field, SecretStr, ValidationError, field_validator
from pydantic_core import PydanticCustomError
from pydantic_settings import BaseSettings, SettingsConfigDict

ENV_PREFIX = "TICKETFLOW_AI_"
MIN_SERVICE_KEY_LENGTH = 32

Provider = Literal["fake", "ollama"]
LogLevel = Literal["DEBUG", "INFO", "WARNING", "ERROR"]


class Settings(BaseSettings):
    """Every value comes from the environment or from .env (see .env.example), never from the code.

    Environment variables win over .env, and an empty value means the default.
    """

    model_config = SettingsConfigDict(
        env_prefix=ENV_PREFIX,
        env_file=".env",
        env_file_encoding="utf-8",
        env_ignore_empty=True,
        frozen=True,
    )

    service_key: SecretStr
    """The key the TicketFlow API sends as `Authorization: Bearer <key>` on every /v1 request."""

    host: str = "127.0.0.1"
    """Loopback by default, so only this machine can reach the service."""

    port: int = Field(default=8090, ge=1, le=65535)

    log_level: LogLevel = "INFO"

    docs_enabled: bool = False
    """Serves the OpenAPI document at /openapi.json and its viewer at /docs."""

    chat_provider: Provider = "fake"

    embedding_provider: Provider = "fake"

    @field_validator("service_key")
    @classmethod
    def _long_enough(cls, value: SecretStr) -> SecretStr:
        # A message of our own: pydantic's would give the length of what was sent.
        if len(value.get_secret_value()) < MIN_SERVICE_KEY_LENGTH:
            raise PydanticCustomError(
                "service_key_too_short",
                "must be at least {minimum} characters",
                {"minimum": MIN_SERVICE_KEY_LENGTH},
            )
        return value

    @field_validator("log_level", mode="before")
    @classmethod
    def _upper_case_level(cls, value: object) -> object:
        return value.upper() if isinstance(value, str) else value


def describe_errors(error: ValidationError) -> str:
    """Explain invalid settings without repeating their values, which may be secrets."""
    lines = ["Invalid AI service settings:"]
    for item in error.errors(include_url=False, include_context=False, include_input=False):
        name = "_".join(str(part) for part in item["loc"]).upper()
        if not name.startswith(ENV_PREFIX):
            name = ENV_PREFIX + name
        lines.append(f"  {name}: {item['msg']}")
    return "\n".join(lines)
