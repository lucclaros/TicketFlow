"""The TicketFlow API, as a run reads it: with the run's delegated token, never the service key
(AD-02).

The token carries the access of the person who started the run, read-only, so the API itself
decides what the run may see. Errors name the status or the failure, never a body, which may hold
ticket text.
"""

import json
from datetime import datetime
from typing import Any, Literal
from uuid import UUID

import httpx2
from pydantic import BaseModel, ConfigDict, ValidationError
from pydantic.alias_generators import to_camel

from .settings import Settings

ApiErrorCode = Literal["ticket_not_found", "access_denied", "api_unavailable", "api_error"]


class ApiError(Exception):
    """A request to the API failed. `code` becomes the run's error code."""

    def __init__(self, code: ApiErrorCode, reason: str) -> None:
        super().__init__(f"The TicketFlow API {reason}")
        self.code = code
        self.reason = reason


class _ApiModel(BaseModel):
    """The API's JSON uses camelCase names, and fields it adds later are ignored."""

    model_config = ConfigDict(
        alias_generator=to_camel, populate_by_name=True, frozen=True, extra="ignore"
    )


class Ticket(_ApiModel):
    id: UUID
    number: int
    title: str
    description: str
    status: str
    priority: str


class Comment(_ApiModel):
    by_requester: bool
    """Whether the person who opened the ticket wrote it, as opposed to someone from support."""
    body: str
    created_at: datetime


def api_client(
    settings: Settings, *, transport: httpx2.AsyncBaseTransport | None = None
) -> httpx2.AsyncClient:
    """An HTTP client for the API that ignores proxy settings from the environment, which would see
    the run's token, and follows no redirect. Tests pass a transport that plays the API."""
    return httpx2.AsyncClient(
        base_url=str(settings.api_url),
        timeout=settings.api_timeout_seconds,
        trust_env=False,
        follow_redirects=False,
        transport=transport,
    )


class TicketFlowApi:
    """The API endpoints a run reads, with one run's token."""

    def __init__(self, client: httpx2.AsyncClient, token: str) -> None:
        self._client = client
        self._headers = {"Authorization": f"Bearer {token}"}

    async def ticket(self, ticket_id: UUID) -> Ticket:
        body = await self._get(f"/api/tickets/{ticket_id}")
        try:
            return Ticket.model_validate(body)
        except ValidationError:
            raise ApiError("api_error", "answered a ticket of an unexpected shape") from None

    async def comments(self, ticket_id: UUID) -> list[Comment]:
        body = await self._get(f"/api/tickets/{ticket_id}/comments")
        try:
            if not isinstance(body, list):
                raise ValueError("not a list")
            return [Comment.model_validate(item) for item in body]
        except (ValidationError, ValueError):
            raise ApiError("api_error", "answered comments of an unexpected shape") from None

    async def _get(self, path: str) -> Any:
        try:
            response = await self._client.get(path, headers=self._headers)
        except httpx2.TimeoutException:
            raise ApiError("api_unavailable", "timed out") from None
        except httpx2.TransportError as error:
            raise ApiError(
                "api_unavailable", f"could not be reached ({type(error).__name__})"
            ) from None

        status = response.status_code
        if status in (401, 403):
            raise ApiError("access_denied", f"answered {status}")
        if status == 404:
            raise ApiError("ticket_not_found", "answered 404")
        if status == 429 or status >= 500:
            raise ApiError("api_unavailable", f"answered {status}")
        if status != 200:
            raise ApiError("api_error", f"answered {status}")
        try:
            return response.json()
        except (json.JSONDecodeError, UnicodeDecodeError):
            raise ApiError("api_error", "answered something other than JSON") from None
