"""The TicketFlow API, as a run reads it: with the run's delegated token, never the service key
(AD-02). The MCP server reads it too, with a personal token.

The token carries the access of one person, read-only, so the API itself decides what may be seen.
Errors name the status or the failure, never a body, which may hold ticket text.

A password or a sign-in code that somebody wrote in a ticket is hidden here, before any model or MCP
client has the text.
"""

import json
from datetime import datetime
from typing import Annotated, Any, Literal, Protocol
from uuid import UUID

import httpx2
from pydantic import AfterValidator, BaseModel, ConfigDict, HttpUrl, ValidationError
from pydantic.alias_generators import to_camel

from .credentials import hide_secrets

ApiErrorCode = Literal["ticket_not_found", "access_denied", "api_unavailable", "api_error"]

Written = Annotated[str, AfterValidator(hide_secrets)]
"""What a person wrote in a ticket, without the passwords that it states."""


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


class Category(_ApiModel):
    name: str


class Transition(_ApiModel):
    status: str
    requires_comment: bool


class TicketActions(_ApiModel):
    """What the run's person can do with the ticket as it is now."""

    take: bool
    assign: bool
    classify: bool
    transitions: list[Transition]


class Ticket(_ApiModel):
    id: UUID
    number: int
    title: Written
    description: Written
    status: str
    priority: str
    category: Category
    assignee_id: UUID | None
    version: int
    actions: TicketActions


class TicketSummary(_ApiModel):
    id: UUID
    number: int
    title: Written
    status: str
    priority: str
    category_name: str


class SimilarTicket(_ApiModel):
    """Another ticket about the same thing. The API leaves people's names out."""

    id: UUID
    number: int
    title: Written
    status: str
    category_name: str


class SimilarTickets(_ApiModel):
    ready: bool
    """False while the ticket waits for its embedding: there is nothing to compare yet."""
    items: list[SimilarTicket]


class TicketPage(_ApiModel):
    total_count: int
    items: list[TicketSummary]


class CategoryOption(_ApiModel):
    id: int
    name: str


class KbPassage(_ApiModel):
    document_title: str
    audience: str
    heading: str | None
    page: int | None
    text: str
    similarity: float


class _KbResults(_ApiModel):
    items: list[KbPassage]


class HistoryEvent(_ApiModel):
    event_type: str
    old_value: str | None
    new_value: str | None
    occurred_at: datetime


class Comment(_ApiModel):
    by_requester: bool
    """Whether the person who opened the ticket wrote it, as opposed to someone from support."""
    body: Written
    created_at: datetime


class ApiSettings(Protocol):
    """Where the API is. The service's settings have it, and the MCP server's."""

    @property
    def api_url(self) -> HttpUrl: ...

    @property
    def api_timeout_seconds(self) -> float: ...


def api_client(
    settings: ApiSettings, *, transport: httpx2.AsyncBaseTransport | None = None
) -> httpx2.AsyncClient:
    """An HTTP client for the API that ignores proxy settings from the environment, which would see
    the token, and follows no redirect. Tests pass a transport that plays the API."""
    return httpx2.AsyncClient(
        base_url=str(settings.api_url),
        timeout=settings.api_timeout_seconds,
        trust_env=False,
        follow_redirects=False,
        transport=transport,
    )


class TicketFlowApi:
    """The API endpoints that accept a token, with one token."""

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

    async def history(self, ticket_id: UUID) -> list[HistoryEvent]:
        body = await self._get(f"/api/tickets/{ticket_id}/history")
        try:
            if not isinstance(body, list):
                raise ValueError("not a list")
            return [HistoryEvent.model_validate(item) for item in body]
        except (ValidationError, ValueError):
            raise ApiError("api_error", "answered a history of an unexpected shape") from None

    async def search_tickets(self, text: str, *, limit: int) -> list[TicketSummary]:
        """The latest tickets whose title has the text, among those the run's person can see."""
        return (await self.find_tickets({"search": text}, limit=limit)).items

    async def find_tickets(self, filters: dict[str, str], *, limit: int) -> TicketPage:
        """The first page of the list, with the API's own filters."""
        body = await self._get("/api/tickets", {**filters, "pageSize": str(limit)})
        try:
            return TicketPage.model_validate(body)
        except ValidationError:
            raise ApiError("api_error", "answered tickets of an unexpected shape") from None

    async def similar_tickets(self, ticket_id: UUID, *, limit: int) -> SimilarTickets:
        """The most similar first, among those the run's person can see."""
        body = await self._get(f"/api/tickets/{ticket_id}/similar", {"limit": str(limit)})
        try:
            return SimilarTickets.model_validate(body)
        except ValidationError:
            raise ApiError("api_error", "answered similar tickets of an unexpected shape") from None

    async def categories(self) -> list[CategoryOption]:
        body = await self._get("/api/categories")
        try:
            if not isinstance(body, list):
                raise ValueError("not a list")
            return [CategoryOption.model_validate(item) for item in body]
        except (ValidationError, ValueError):
            raise ApiError("api_error", "answered categories of an unexpected shape") from None

    async def search_knowledge_base(self, question: str, *, limit: int) -> list[KbPassage]:
        """The nearest passages, among those that the token's person may read."""
        body = await self._get("/api/kb/search", {"q": question, "limit": str(limit)})
        try:
            return _KbResults.model_validate(body).items
        except ValidationError:
            raise ApiError("api_error", "answered passages of an unexpected shape") from None

    async def _get(self, path: str, params: dict[str, str] | None = None) -> Any:
        try:
            response = await self._client.get(path, params=params, headers=self._headers)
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
