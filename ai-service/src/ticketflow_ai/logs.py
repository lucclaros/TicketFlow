"""JSON logs that carry the request ID, and the redaction that keeps secrets out of them.

Nothing logs headers, query strings or bodies. Redaction is a second line of defense: it hides the
service key, the credentials of the request being handled and anything shaped like a bearer token,
even when some code logs them by mistake.
"""

import json
import logging
import re
import sys
from contextvars import ContextVar
from datetime import UTC, datetime
from typing import IO, Any

REDACTED = "[REDACTED]"

# Shorter values are not treated as secrets: hiding every "abc" would garble the logs.
MIN_SECRET_LENGTH = 8

request_id_var: ContextVar[str | None] = ContextVar("request_id", default=None)
"""The ID of the request being handled, set by RequestContextMiddleware."""

request_secrets_var: ContextVar[tuple[str, ...]] = ContextVar("request_secrets", default=())
"""The credentials the request being handled carries, hidden from logs while it runs."""

# HTTP client libraries log each request's full URL, query string included, at INFO level. Only
# their warnings and errors are kept.
QUIET_LOGGERS = ("httpx2", "httpcore2", "httpx", "httpcore")

# Uvicorn's own loggers, which configure_logging sends through the root handler.
UVICORN_LOGGERS = ("uvicorn", "uvicorn.error", "uvicorn.access")

_secrets: set[str] = set()
_BEARER = re.compile(rf"\b(bearer)\s+[^\s\"',;]{{{MIN_SECRET_LENGTH},}}", re.IGNORECASE)
_RECORD_ATTRIBUTES = frozenset(vars(logging.LogRecord("", 0, "", 0, None, None, None))) | {
    "message",
    "asctime",
    # Uvicorn's copy of the message, with terminal color codes.
    "color_message",
}


def register_secret(value: str) -> None:
    """Hide a long-lived secret, such as the service key, in every log line from now on."""
    if len(value) >= MIN_SECRET_LENGTH:
        _secrets.add(value)


def redact(text: str) -> str:
    """Replace the known secrets, and any bearer credential, with a marker."""
    secrets = {*_secrets, *(s for s in request_secrets_var.get() if len(s) >= MIN_SECRET_LENGTH)}
    for secret in sorted(secrets, key=len, reverse=True):
        # JSON escapes quotes and backslashes, so the encoded form is replaced too.
        for form in {secret, json.dumps(secret, ensure_ascii=False)[1:-1]}:
            text = text.replace(form, REDACTED)
    return _BEARER.sub(rf"\1 {REDACTED}", text)


class JsonFormatter(logging.Formatter):
    """One JSON object per line. Values passed through `extra` become fields of the object."""

    def format(self, record: logging.LogRecord) -> str:
        time = datetime.fromtimestamp(record.created, tz=UTC)
        entry: dict[str, Any] = {
            "time": time.isoformat(timespec="milliseconds").replace("+00:00", "Z"),
            "level": record.levelname,
            "logger": record.name,
            "message": record.getMessage(),
        }
        request_id = request_id_var.get()
        if request_id is not None:
            entry["requestId"] = request_id
        for key, value in vars(record).items():
            if key not in _RECORD_ATTRIBUTES and not key.startswith("_"):
                entry[key] = value
        if record.exc_info:
            entry["exception"] = self.formatException(record.exc_info)
        if record.stack_info:
            entry["stack"] = self.formatStack(record.stack_info)
        return redact(json.dumps(entry, ensure_ascii=False, default=str))


def configure_logging(level: str, stream: IO[str] | None = None) -> None:
    """Send every log record, uvicorn's included, through one JSON handler."""
    handler = logging.StreamHandler(stream if stream is not None else sys.stdout)
    handler.setFormatter(JsonFormatter())
    root = logging.getLogger()
    root.handlers = [handler]
    root.setLevel(level)
    for name in UVICORN_LOGGERS:
        logger = logging.getLogger(name)
        logger.handlers = []
        logger.propagate = True
    for name in QUIET_LOGGERS:
        logging.getLogger(name).setLevel(logging.WARNING)
