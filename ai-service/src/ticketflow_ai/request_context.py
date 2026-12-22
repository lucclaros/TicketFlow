"""Request IDs, one access log line per request, and a 500 problem for unhandled errors."""

import logging
import re
import time
import uuid

from starlette.datastructures import Headers, MutableHeaders
from starlette.types import ASGIApp, Message, Receive, Scope, Send

from .errors import problem_response
from .logs import request_id_var, request_secrets_var

REQUEST_ID_HEADER = "X-Request-ID"

# Headers that carry credentials: the service key, and the delegated run token of POST /v1/runs
# (T-013). Their values are never logged, and the log redaction hides them while the request runs.
CREDENTIAL_HEADERS = ("authorization", "x-run-token")

# Accepts UUIDs, W3C trace IDs and ASP.NET Core trace identifiers. Anything else is replaced.
_VALID_REQUEST_ID = re.compile(r"[A-Za-z0-9][A-Za-z0-9._:-]{0,127}")

access_logger = logging.getLogger("ticketflow_ai.access")
logger = logging.getLogger(__name__)


def _request_id(headers: Headers) -> str:
    incoming = headers.get(REQUEST_ID_HEADER)
    if incoming is not None and _VALID_REQUEST_ID.fullmatch(incoming):
        return incoming
    return uuid.uuid4().hex


def _credentials(headers: Headers) -> tuple[str, ...]:
    values: list[str] = []
    for name in CREDENTIAL_HEADERS:
        for value in headers.getlist(name):
            values.append(value)
            _, _, credential = value.partition(" ")
            values.append(credential)
    return tuple(values)


class RequestContextMiddleware:
    """Takes the request ID from the X-Request-ID header, or makes one, and returns it.

    The access log line has the method, the path without the query string, the status and the
    duration: never headers, query strings or bodies, which may carry secrets.
    """

    def __init__(self, app: ASGIApp) -> None:
        self.app = app

    async def __call__(self, scope: Scope, receive: Receive, send: Send) -> None:
        if scope["type"] != "http":
            await self.app(scope, receive, send)
            return

        headers = Headers(scope=scope)
        request_id = _request_id(headers)
        request_id_token = request_id_var.set(request_id)
        secrets_token = request_secrets_var.set(_credentials(headers))
        status = 500
        response_started = False
        started_at = time.perf_counter()

        async def send_with_request_id(message: Message) -> None:
            nonlocal status, response_started
            if message["type"] == "http.response.start":
                response_started = True
                status = message["status"]
                MutableHeaders(scope=message)[REQUEST_ID_HEADER] = request_id
            await send(message)

        try:
            await self.app(scope, receive, send_with_request_id)
        except Exception:
            logger.exception("Unhandled error")
            if response_started:
                raise
            response = problem_response(
                500, "internal_error", "The AI service could not handle the request."
            )
            await response(scope, receive, send_with_request_id)
        finally:
            path: str = scope["path"]
            access_logger.log(
                # Health checks are frequent and say little.
                logging.DEBUG if path == "/health" else logging.INFO,
                "%s %s %s",
                scope["method"],
                path,
                status,
                extra={
                    "method": scope["method"],
                    "path": path,
                    "status": status,
                    "durationMs": round((time.perf_counter() - started_at) * 1000, 1),
                },
            )
            request_secrets_var.reset(secrets_token)
            request_id_var.reset(request_id_token)
