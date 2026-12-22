"""The TicketFlow API's ticket endpoints, played through httpx2.MockTransport. Nothing leaves the
process. Every token here is a fake value."""

from dataclasses import dataclass
from typing import Any
from uuid import UUID

import httpx2

RUN_TOKEN = "tfd_test-run-token-0123456789-abcdefghijklmnopq"
TICKET_ID = UUID("0193a5b0-0000-7000-8000-000000000001")
TICKET_PATH = f"/api/tickets/{TICKET_ID}"
COMMENTS_PATH = f"/api/tickets/{TICKET_ID}/comments"


@dataclass(frozen=True)
class Seen:
    method: str
    path: str
    authorization: str | None


def comment(body: str, *, by_requester: bool, minute: int) -> dict[str, Any]:
    """A comment as the API returns it, written at this minute of the day."""
    return {
        "id": f"0193a5b0-0000-7000-8000-{minute:012d}",
        "authorName": "Rita Requester" if by_requester else "Alex Agent",
        "byRequester": by_requester,
        "body": body,
        "createdAt": f"2026-12-22T09:{minute:02d}:00+00:00",
    }


def ticket() -> dict[str, Any]:
    """A ticket as the API returns it, fields the service does not read included."""
    return {
        "id": str(TICKET_ID),
        "number": 42,
        "title": "Printer jams on every page",
        "description": "Since Monday the office printer jams after each page.",
        "status": "InProgress",
        "priority": "High",
        "category": {"id": 2, "name": "Hardware"},
        "requesterName": "Rita Requester",
        "assigneeName": "Alex Agent",
        "assigneeId": "0193a5b0-0000-7000-8000-0000000000a1",
        "createdAt": "2026-12-22T09:00:00+00:00",
        "updatedAt": "2026-12-22T09:30:00+00:00",
        "version": 7,
        "actions": {"comment": True},
    }


class FakeApi:
    """Answers the ticket and its conversation to the run's token, and 401 to anything else. A path
    in `statuses` gets that status instead; `error`, when set, is raised for every request."""

    def __init__(self, comments: list[dict[str, Any]] | None = None) -> None:
        self.ticket = ticket()
        self.comments = (
            comments
            if comments is not None
            else [
                comment("It jams again.", by_requester=True, minute=10),
                comment("Which printer model is it?", by_requester=False, minute=20),
            ]
        )
        self.statuses: dict[str, int] = {}
        self.error: Exception | None = None
        self.seen: list[Seen] = []

    def handle(self, request: httpx2.Request) -> httpx2.Response:
        path = request.url.path
        self.seen.append(Seen(request.method, path, request.headers.get("authorization")))
        if self.error is not None:
            raise self.error
        if request.headers.get("authorization") != f"Bearer {RUN_TOKEN}":
            return httpx2.Response(401)
        if path in self.statuses:
            return httpx2.Response(self.statuses[path], json={"code": "refused"})
        if path == TICKET_PATH:
            return httpx2.Response(200, json=self.ticket)
        if path == COMMENTS_PATH:
            return httpx2.Response(200, json=self.comments)
        return httpx2.Response(404, json={"code": "ticket_not_found"})

    def transport(self) -> httpx2.MockTransport:
        return httpx2.MockTransport(self.handle)
