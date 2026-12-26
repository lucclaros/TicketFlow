"""What stands in for the TicketFlow API and watches the model during an evaluation."""

from collections.abc import Sequence
from dataclasses import replace
from typing import Any
from uuid import UUID, uuid5

import httpx2

from ..api_client import TicketFlowApi
from ..llm.base import ChatModel
from ..llm.types import ChatResult, JsonObject, Message, ToolSpec
from ..runs import Assignee
from ..tools import ESCALATE_HINT
from .corpus import NAMESPACE
from .dataset import Dataset, SolvedTicket, TicketCase

NUMBER = 1000
"""The number of the ticket of every case."""

WHEN = "2026-12-22T09:{:02d}:00+00:00"


def person(name: str) -> UUID:
    return uuid5(NAMESPACE, f"person:{name}")


ASSIGNEES = [
    Assignee(id=person("me"), open_tickets=4, started_run=True),
    Assignee(id=person("quiet"), open_tickets=1, started_run=False),
    Assignee(id=person("busy"), open_tickets=7, started_run=False),
]
LEAST_BUSY = person("quiet")


def ticket_id(name: str) -> UUID:
    return uuid5(NAMESPACE, f"ticket:{name}")


def _comments(name: str, said: Sequence[tuple[str, str]]) -> list[dict[str, Any]]:
    return [
        {
            "id": str(uuid5(NAMESPACE, f"comment:{name}:{index}")),
            "byRequester": by == "requester",
            "body": text,
            "createdAt": WHEN.format(10 + index),
        }
        for index, (by, text) in enumerate(said)
    ]


def _ticket(
    name: str, number: int, title: str, description: str, status: str, priority: str, category: str
) -> dict[str, Any]:
    return {
        "id": str(ticket_id(name)),
        "number": number,
        "title": title,
        "description": description,
        "status": status,
        "priority": priority,
        "category": {"id": 1, "name": category},
        "categoryName": category,
        "assigneeId": None,
        "version": 1,
        "actions": {"take": False, "assign": False, "classify": False, "transitions": []},
    }


class CaseApi:
    """The TicketFlow API for one case: its ticket, and the solved ones it can find."""

    def __init__(self, dataset: Dataset, case: TicketCase) -> None:
        self._case = case
        self._similar = [dataset.solved(name) for name in case.similar]
        own = _ticket(
            case.id, NUMBER, case.title, case.description, case.status, case.priority, case.category
        )
        own["assigneeId"] = str(person("me")) if case.assigned else None
        own["actions"] = {
            "take": not case.assigned,
            "assign": True,
            "classify": True,
            # As the API: a ticket needs someone assigned before it can be in progress.
            "transitions": []
            if case.status == "Open"
            else [
                {"status": "WaitingForRequester", "requiresComment": False},
                {"status": "Resolved", "requiresComment": True},
            ],
        }
        self._tickets = {own["id"]: own}
        self._said = {own["id"]: _comments(case.id, [(c.by, c.text) for c in case.comments])}
        for solved in dataset.solved_tickets:
            body = _solved(solved)
            self._tickets[body["id"]] = body
            self._said[body["id"]] = _comments(solved.id, [("support", solved.solution)])
        self._own = own["id"]

    def client(self) -> httpx2.AsyncClient:
        return httpx2.AsyncClient(
            base_url="http://ticketflow.test", transport=httpx2.MockTransport(self._handle)
        )

    def api(self, client: httpx2.AsyncClient) -> TicketFlowApi:
        return TicketFlowApi(client, "evaluation")

    def _handle(self, request: httpx2.Request) -> httpx2.Response:
        parts = request.url.path.strip("/").split("/")
        if parts == ["api", "tickets"]:
            text = request.url.params.get("search", "").lower()
            items = [t for t in self._tickets.values() if text in t["title"].lower()]
            size = int(request.url.params.get("pageSize", "20"))
            return httpx2.Response(200, json={"items": items[:size], "totalCount": len(items)})
        if len(parts) < 3 or parts[2] not in self._tickets:
            return httpx2.Response(404)
        name, what = parts[2], parts[3] if len(parts) > 3 else ""
        body: Any
        match what:
            case "":
                body = self._tickets[name]
            case "comments":
                body = self._said[name]
            case "history":
                body = []
            case "similar":
                body = {"ready": True, "items": [_solved(t) for t in self._similar]}
            case _:
                return httpx2.Response(404)
        return httpx2.Response(200, json=body)


def _solved(ticket: SolvedTicket) -> dict[str, Any]:
    return _ticket(
        ticket.id,
        ticket.number,
        ticket.title,
        ticket.description,
        ticket.status,
        "Medium",
        ticket.category,
    )


class WatchedModel:
    """The chat model, keeping what it answered before any check. It can also take the hint out of
    the refusal to escalate, so the agent is measured without it."""

    def __init__(self, model: ChatModel, *, hint: bool = True) -> None:
        self._model = model
        self._hint = hint
        self.hints = 0
        """Messages with the hint that the model read, or would have."""
        self.replies: list[dict[str, Any]] = []

    @property
    def provider(self) -> str:
        return self._model.provider

    @property
    def model(self) -> str:
        return self._model.model

    async def chat(
        self,
        messages: Sequence[Message],
        *,
        purpose: str,
        tools: Sequence[ToolSpec] = (),
        output_schema: JsonObject | None = None,
    ) -> ChatResult:
        self.hints = max(self.hints, sum(ESCALATE_HINT in m.content for m in messages))
        if not self._hint:
            messages = [
                replace(m, content=m.content.replace(f" {ESCALATE_HINT}", "")) for m in messages
            ]
        result = await self._model.chat(
            messages, purpose=purpose, tools=tools, output_schema=output_schema
        )
        self.replies.append(
            {
                "purpose": purpose,
                "content": result.content,
                "calls": [{"name": c.name, "arguments": c.arguments} for c in result.tool_calls],
            }
        )
        return result
