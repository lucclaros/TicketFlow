"""The service key: every path under /v1 needs it (AD-02)."""

import hashlib
import hmac

from starlette.datastructures import Headers
from starlette.types import ASGIApp, Receive, Scope, Send

from .errors import problem_response

SERVICE_PREFIX = "/v1"


def is_service_path(path: str) -> bool:
    """True for /v1 and everything under it."""
    return path == SERVICE_PREFIX or path.startswith(SERVICE_PREFIX + "/")


def _digest(value: str) -> bytes:
    return hashlib.sha256(value.encode("utf-8")).digest()


def key_matches(provided: str, expected_digest: bytes) -> bool:
    """Compare in constant time.

    Both sides are SHA-256 digests of the same length, so the time depends on neither the key nor
    the length of what the client sent.
    """
    return hmac.compare_digest(_digest(provided), expected_digest)


class ServiceKeyMiddleware:
    """Checks the service key before routing, so unknown paths under /v1 answer 401 as well.

    A route added under /v1 later is protected without anything to remember.
    """

    def __init__(self, app: ASGIApp, service_key: str) -> None:
        self.app = app
        self._expected_digest = _digest(service_key)

    async def __call__(self, scope: Scope, receive: Receive, send: Send) -> None:
        if (
            scope["type"] == "http"
            and is_service_path(scope["path"])
            and not self._authorized(Headers(scope=scope))
        ):
            response = problem_response(
                401,
                "service_key_required",
                "A valid service key is required.",
                headers={"WWW-Authenticate": "Bearer"},
            )
            await response(scope, receive, send)
            return
        await self.app(scope, receive, send)

    def _authorized(self, headers: Headers) -> bool:
        scheme, _, credential = headers.get("authorization", "").partition(" ")
        if scheme.lower() != "bearer" or not credential:
            return False
        return key_matches(credential, self._expected_digest)
