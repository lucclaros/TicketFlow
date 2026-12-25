"""The TicketFlow API's ticket endpoints, played through httpx2.MockTransport. Nothing leaves the
process. Every token here is a fake value."""

from dataclasses import dataclass
from typing import Any
from uuid import UUID

import httpx2

RUN_TOKEN = "tfd_test-run-token-0123456789-abcdefghijklmnopq"
PERSONAL_TOKEN = "tfp_test-personal-token-0123456789-abcdefghijk"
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
        "actions": {
            "take": False,
            "assign": True,
            "unassign": False,
            "classify": True,
            "comment": True,
            "transitions": [
                {"status": "WaitingForRequester", "requiresComment": False},
                {"status": "Resolved", "requiresComment": True},
            ],
        },
    }


OTHER_ID = UUID("0193a5b0-0000-7000-8000-000000000002")
SIMILAR_PATH = f"/api/tickets/{TICKET_ID}/similar"


def similar(**change: Any) -> dict[str, Any]:
    """The other ticket, as the API lists it among the similar ones."""
    return {
        "id": str(OTHER_ID),
        "number": 7,
        "title": "Printer jams with thick paper",
        "status": "Resolved",
        "categoryName": "Hardware",
        "similarity": 0.91,
    } | change


def other_ticket() -> dict[str, Any]:
    """Another ticket, which a search finds."""
    return ticket() | {
        "id": str(OTHER_ID),
        "number": 7,
        "title": "Printer jams with thick paper",
        "description": "It jams with cards.",
        "status": "Resolved",
        "version": 3,
    }


class FakeApi:
    """Answers the ticket and its conversation to its token, and 401 to anything else. A path
    in `statuses` gets that status instead; `error`, when set, is raised for every request."""

    def __init__(
        self, comments: list[dict[str, Any]] | None = None, *, token: str = RUN_TOKEN
    ) -> None:
        self.token = token
        self.passages: list[dict[str, Any]] = []
        self.ticket = ticket()
        self.comments = (
            comments
            if comments is not None
            else [
                comment("It jams again.", by_requester=True, minute=10),
                comment("Which printer model is it?", by_requester=False, minute=20),
            ]
        )
        self.other = other_ticket()
        self.other_comments = [comment("Use the side tray.", by_requester=False, minute=5)]
        self.history: list[dict[str, Any]] = [
            {
                "id": "0193a5b0-0000-7000-8000-0000000000b1",
                "eventType": "AssigneeChanged",
                "actorName": "Ada Admin",
                "oldValue": None,
                "newValue": "Alex Agent",
                "commentId": None,
                "comment": None,
                "occurredAt": "2026-12-22T09:05:00+00:00",
            }
        ]
        self.similar: dict[str, Any] = {"ready": True, "items": []}
        self.searches: list[dict[str, str]] = []
        self.statuses: dict[str, int] = {}
        self.error: Exception | None = None
        self.seen: list[Seen] = []

    def handle(self, request: httpx2.Request) -> httpx2.Response:
        path = request.url.path
        self.seen.append(Seen(request.method, path, request.headers.get("authorization")))
        if self.error is not None:
            raise self.error
        if request.headers.get("authorization") != f"Bearer {self.token}":
            return httpx2.Response(401)
        if path in self.statuses:
            return httpx2.Response(self.statuses[path], json={"code": "refused"})
        if path == TICKET_PATH:
            return httpx2.Response(200, json=self.ticket)
        if path == COMMENTS_PATH:
            return httpx2.Response(200, json=self.comments)
        if path == SIMILAR_PATH:
            return httpx2.Response(200, json=self.similar)
        if path == "/api/tickets":
            query = dict(request.url.params)
            self.searches.append(query)
            text = query.get("search", "").lower()
            found = [t for t in (self.ticket, self.other) if text in t["title"].lower()]
            items = [t | {"categoryName": t["category"]["name"]} for t in found]
            return httpx2.Response(200, json={"items": items, "totalCount": len(items)})
        if path == "/api/categories":
            return httpx2.Response(200, json=[{"id": 2, "name": "Hardware"}])
        if path == "/api/kb/search":
            self.searches.append(dict(request.url.params))
            return httpx2.Response(200, json={"items": self.passages})
        other = f"/api/tickets/{OTHER_ID}"
        if path in (f"{TICKET_PATH}/history", f"{other}/history"):
            return httpx2.Response(200, json=self.history)
        if path == other:
            return httpx2.Response(200, json=self.other)
        if path == f"{other}/comments":
            return httpx2.Response(200, json=self.other_comments)
        return httpx2.Response(404, json={"code": "ticket_not_found"})

    def transport(self) -> httpx2.MockTransport:
        return httpx2.MockTransport(self.handle)
