"""Settings, read from TICKETFLOW_AI_* environment variables and from an optional .env file."""

import ipaddress
from decimal import Decimal
from typing import Annotated, ClassVar, Literal, Self

from pydantic import (
    Field,
    HttpUrl,
    SecretStr,
    ValidationError,
    field_validator,
    model_validator,
)
from pydantic_core import PydanticCustomError
from pydantic_settings import BaseSettings, SettingsConfigDict

ENV_PREFIX = "TICKETFLOW_AI_"
MCP_ENV_PREFIX = "TICKETFLOW_MCP_"
MIN_SERVICE_KEY_LENGTH = 32

ChatProvider = Literal["fake", "ollama", "anthropic", "openai"]
EmbeddingProvider = Literal["fake", "ollama", "openai"]
Effort = Literal["low", "medium", "high", "xhigh", "max"]
Price = Annotated[Decimal, Field(ge=0, le=10_000, allow_inf_nan=False)]
LogLevel = Literal["DEBUG", "INFO", "WARNING", "ERROR"]


class ModelSettings(BaseSettings):
    """What the model layer needs (AD-09). The smoke command reads only these, so it needs no
    service key, and it ignores the service's other variables.

    Every value comes from the environment or from .env (see .env.example), never from the code.
    Environment variables win over .env, and an empty value means the default.
    """

    model_config = SettingsConfigDict(
        env_prefix=ENV_PREFIX,
        env_file=".env",
        env_file_encoding="utf-8",
        env_ignore_empty=True,
        frozen=True,
        extra="ignore",
    )

    chat_provider: ChatProvider = "fake"
    """anthropic and openai are paid, and ticket text leaves the machine. Each needs its key, a
    model and the model's prices, and there are no defaults for them."""

    embedding_provider: EmbeddingProvider = "fake"
    """openai is paid too, and receives the knowledge base and the tickets."""

    anthropic_api_key: SecretStr | None = None

    openai_api_key: SecretStr | None = None

    ollama_url: HttpUrl = HttpUrl("http://127.0.0.1:11434")

    chat_model: str = Field(default="qwen3:1.7b", min_length=1)
    """At most about 2 GB on disk (D-008), under Apache 2.0 or MIT (D-016), and chosen from the
    smoke command's measurement."""

    chat_think: bool = False
    """Sent as Ollama's `think` on every chat request. Off unless a measurement shows it is needed
    (D-016): Qwen3 thinks unless told not to."""

    embedding_model: str = Field(default="nomic-embed-text", min_length=1)
    """768 dimensions (AD-10)."""

    chat_effort: Effort = "medium"
    """How much a paid chat model thinks before it answers."""

    chat_input_price: Price | None = None
    """This price and the next ones are in US dollars per million tokens, and only the paid
    providers use them: the cost of every call comes from them (AD-09)."""

    chat_output_price: Price | None = None

    chat_cached_input_price: Price | None = None
    """For input read from the provider's cache. Without a value, the input price."""

    chat_cache_write_price: Price | None = None
    """For input written to the provider's cache. Without a value, the input price."""

    embedding_input_price: Price | None = None

    model_timeout_seconds: float = Field(default=120.0, gt=0, le=600)
    """For each attempt of a model call."""

    model_max_attempts: int = Field(default=3, ge=1, le=5)
    """Timeouts, 429 and 5xx answers are retried, up to this many attempts in all."""

    model_keep_alive_seconds: int = Field(default=120, ge=0, le=120)
    """How long Ollama keeps a model loaded after a request: at most 2 minutes (D-010)."""

    paid_uses: ClassVar[frozenset[str]] = frozenset({"chat", "embedding"})
    """What a process calls. It needs the keys of those providers only (R-024-2)."""

    @model_validator(mode="after")
    def _paid_providers_are_complete(self) -> Self:
        needed: list[str] = []
        if "chat" in self.paid_uses and self.chat_provider in ("anthropic", "openai"):
            needed += [
                f"{self.chat_provider}_api_key",
                "chat_model",
                "chat_input_price",
                "chat_output_price",
            ]
        if "embedding" in self.paid_uses and self.embedding_provider == "openai":
            needed += ["openai_api_key", "embedding_model", "embedding_input_price"]
        # A default model is one of Ollama's.
        missing = [
            name
            for name in dict.fromkeys(needed)
            if name not in self.model_fields_set or not _given(getattr(self, name))
        ]
        if missing:
            raise PydanticCustomError(
                "paid_provider",
                "a paid provider also needs {names}",
                {"names": ", ".join(f"{ENV_PREFIX}{name.upper()}" for name in missing)},
            )
        return self


class SmokeSettings(ModelSettings):
    """The smoke command's: it uses Ollama whatever the providers are, so it needs no key."""

    paid_uses: ClassVar[frozenset[str]] = frozenset()


def _given(value: object) -> bool:
    return value is not None and not (
        isinstance(value, SecretStr) and not value.get_secret_value().strip()
    )


class WorkerSettings(ModelSettings):
    """What the ingestion worker needs, the model layer's included. The service accepts the same
    variables, so one .env serves both, and the worker ignores the service's own."""

    paid_uses: ClassVar[frozenset[str]] = frozenset({"embedding"})

    database_url: SecretStr | None = None
    """The `ai` role's connection, as a URL such as postgresql://ticketflow_ai@localhost/ticketflow
    (AD-03). Without a password in it, asyncpg reads the one in pgpass.conf. The worker needs it,
    and so does the service's search."""

    worker_poll_seconds: float = Field(default=5.0, gt=0, le=300)
    """How often an idle worker looks for jobs."""

    job_timeout_seconds: int = Field(default=900, ge=60, le=7200)
    """A job still running after this long is taken for abandoned, and is claimed again."""

    job_max_attempts: int = Field(default=3, ge=1, le=10)
    """How many times one job may be claimed, before it fails for good."""

    job_model_wait_seconds: int = Field(default=86_400, ge=60, le=604_800)
    """How long after it was queued a job may keep waiting for an embedding model that cannot be
    reached. Until then it goes back to the queue without using an attempt; after, it fails."""

    log_level: LogLevel = "INFO"

    @field_validator("database_url")
    @classmethod
    def _postgresql_url(cls, value: SecretStr | None) -> SecretStr | None:
        # A message of our own, which never repeats the value: it may hold a password.
        if value is not None and not value.get_secret_value().startswith(
            ("postgresql://", "postgres://")
        ):
            raise PydanticCustomError("database_url_scheme", "must be a postgresql:// URL")
        return value

    @field_validator("log_level", mode="before")
    @classmethod
    def _upper_case_level(cls, value: object) -> object:
        return value.upper() if isinstance(value, str) else value


class Settings(WorkerSettings):
    """The service's settings, the model layer's and the worker's included. A TICKETFLOW_AI_
    variable in .env that is not a setting is an error."""

    model_config = SettingsConfigDict(extra="forbid")

    paid_uses: ClassVar[frozenset[str]] = frozenset({"chat", "embedding"})

    service_key: SecretStr
    """The key the TicketFlow API sends as `Authorization: Bearer <key>` on every /v1 request."""

    host: str = "127.0.0.1"
    """Loopback by default, so only this machine can reach the service."""

    port: int = Field(default=8090, ge=1, le=65535)

    docs_enabled: bool = False
    """Serves the OpenAPI document at /openapi.json and its viewer at /docs."""

    api_url: HttpUrl = HttpUrl("http://127.0.0.1:5080")
    """The TicketFlow API. Runs read it with their own delegated token, never the service key."""

    api_timeout_seconds: float = Field(default=10.0, gt=0, le=120)
    """For each request to the TicketFlow API."""

    retrieval_min_similarity: float | None = Field(default=None, ge=0, le=1)
    """Passages less similar to the question than this are left out."""

    @property
    def effective_min_similarity(self) -> float:
        """Without a value: 0.6 for real embeddings, provisional until the evaluation set calibrates
        it (AD-10). It was tried with nomic-embed-text only: another model needs its own. The fake's
        similarities are lower, since it only counts shared words."""
        if self.retrieval_min_similarity is not None:
            return self.retrieval_min_similarity
        return 0.1 if self.embedding_provider == "fake" else 0.6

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


class McpSettings(BaseSettings):
    """The MCP server's settings. The MCP client that starts it sets them in its environment, so it
    reads no .env, where the service keeps its own key and passwords."""

    model_config = SettingsConfigDict(
        env_prefix=MCP_ENV_PREFIX, env_ignore_empty=True, frozen=True, extra="ignore"
    )

    token: SecretStr
    """A personal access token, which a person creates in TicketFlow, under Access tokens."""

    api_url: HttpUrl = HttpUrl("http://127.0.0.1:5080")

    api_timeout_seconds: float = Field(default=35.0, gt=0, le=120)
    """More than the 30 seconds that the API gives a search of the knowledge base."""

    @field_validator("token")
    @classmethod
    def _personal(cls, value: SecretStr) -> SecretStr:
        # Messages of our own, which never repeat the value.
        token = value.get_secret_value()
        if not (token.startswith("tfp_") and token.isascii() and token.isprintable()):
            raise PydanticCustomError(
                "personal_token", "must be a personal access token, which starts with tfp_"
            )
        return value

    @field_validator("api_url")
    @classmethod
    def _encrypted_or_local(cls, value: HttpUrl) -> HttpUrl:
        if value.scheme != "https" and not is_loopback((value.host or "").strip("[]")):
            raise PydanticCustomError(
                "api_url_not_encrypted",
                "must be an https:// URL, unless it is this machine: the token travels in it",
            )
        return value


def is_loopback(host: str) -> bool:
    if host == "localhost":
        return True
    try:
        return ipaddress.ip_address(host).is_loopback
    except ValueError:
        return False


def describe_errors(error: ValidationError, *, prefix: str = ENV_PREFIX) -> str:
    """Explain invalid settings without repeating their values, which may be secrets."""
    lines = [f"Invalid {'MCP server' if prefix == MCP_ENV_PREFIX else 'AI service'} settings:"]
    for item in error.errors(include_url=False, include_context=False, include_input=False):
        if not item["loc"]:
            # About several settings, which the message names.
            lines.append(f"  {item['msg']}")
            continue
        name = "_".join(str(part) for part in item["loc"]).upper()
        if not name.startswith(prefix):
            name = prefix + name
        lines.append(f"  {name}: {item['msg']}")
    return "\n".join(lines)
