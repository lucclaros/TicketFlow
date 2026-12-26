"""The tools of the triage agent (AD-11): five that read, and the others propose an action (AD-07).

A tool that proposes changes nothing: a person decides later, in TicketFlow. None of them takes a
ticket, because they are all about the run's own, and the toolbox fills it in (R-001-1).

Everything a tool returns about people leaves their names out (R-001-11). The text that people wrote
can still have some.
"""

import json
from collections.abc import Awaitable, Callable, Mapping, Sequence
from dataclasses import dataclass, field
from datetime import datetime
from typing import Any
from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field, ValidationError

from .api_client import ApiError, Comment, Ticket, TicketFlowApi
from .credentials import asks_for_a_secret
from .ingestion.text import normalize
from .llm.errors import ModelError
from .llm.types import JsonObject, ToolCall, ToolSpec
from .retrieval import Passage, RetrievalError, Retriever
from .runs import Proposal, ProposalKind, RunError, ToolName, Trace, TriageRequest
from .sources import similar_summary

QUERY_MAX_LENGTH = 100
REASON_MAX_LENGTH = 500
TEXT_MAX_LENGTH = 1200
"""An internal note, or a comment that goes with a new status."""

TICKETS_FOUND = 5
PASSAGES_FOUND = 3
MAX_SOURCES = 20
"""The API's limit for a result, so the model reads no passage beyond it."""

ISSUE_TITLE_MAX_LENGTH = 150
ISSUE_BODY_MAX_LENGTH = 3000

PRIORITIES = ("Low", "Medium", "High", "Urgent")

SELF = "me"
"""How the model names the person who started the run."""

ESCALATE_HINT = "If it is Urgent, propose that priority first, with classify_ticket."
"""The end of a refusal. The evaluation measures the agent without it too (R-020-1)."""


class ToolRefusedError(Exception):
    """Why a call did nothing. The model reads it, and can try something else."""


class Arguments(BaseModel):
    """A field that a tool does not have, such as a ticket to change, is an error."""

    model_config = ConfigDict(extra="forbid")


class NoArguments(Arguments):
    """Whatever the model sends is ignored. It made one up in both real runs, and did not try again
    after the refusal."""

    model_config = ConfigDict(extra="ignore")


class TicketArguments(Arguments):
    number: int = Field(ge=1, description="The number of another ticket that you found.")


class HistoryArguments(Arguments):
    number: int = Field(
        ge=1, description="This ticket's number, or that of another ticket that you found."
    )


class TicketSearchArguments(Arguments):
    query: str = Field(
        min_length=1, description="One or two words that the title of a similar ticket would have."
    )


class KnowledgeSearchArguments(Arguments):
    query: str = Field(min_length=1, description="What you want to know, in a few words.")


class ClassifyArguments(Arguments):
    category: str
    priority: str
    reason: str = Field(description="Why, in one sentence.")


class AssignArguments(Arguments):
    assignee: str
    reason: str = Field(description="Why, in one sentence.")


class StatusArguments(Arguments):
    status: str
    comment: str = Field(default="", description="A message that the requester will read.")
    reason: str = Field(description="Why, in one sentence.")


class NoteArguments(Arguments):
    body: str = Field(description="The note. Only support staff read it.")
    reason: str = Field(description="Why, in one sentence.")


class EscalateArguments(Arguments):
    reason: str = Field(description="Why someone must act now, in one or two sentences.")


class IssueArguments(Arguments):
    title: str = Field(description="The fault, in one line.")
    body: str = Field(
        description="What fails, how to make it fail again, and what should happen instead. Only "
        "what the ticket says. No names of people, addresses or passwords."
    )
    reason: str = Field(description="Why developers have to act, in one sentence.")


class Output(BaseModel):
    """What the model reads of a tool's result."""

    model_config = ConfigDict(frozen=True, extra="forbid")


class SimilarTicket(Output):
    number: int
    title: str
    status: str
    category: str


class SimilarTickets(Output):
    tickets: list[SimilarTicket]


class FoundTicket(SimilarTicket):
    priority: str


class FoundTickets(Output):
    tickets: list[FoundTicket]


class Said(Output):
    by: str
    """"requester" or "support"."""
    text: str


class TicketDetails(FoundTicket):
    description: str
    latest_messages: list[Said]


class Change(Output):
    at: datetime
    change: str
    old: str | None
    new: str | None


class History(Output):
    changes: list[Change]


class FoundPassage(Output):
    document: str
    section: str | None
    audience: str
    text: str


class FoundPassages(Output):
    passages: list[FoundPassage]


class Proposed(Output):
    """Nothing to read here: a small model copied a sentence of it into an internal note."""

    proposed: bool = True


@dataclass(frozen=True, slots=True)
class ToolResult:
    output: Output
    summary: str
    """For the trace."""


Handler = Callable[[Any], Awaitable[ToolResult]]


@dataclass(frozen=True, slots=True)
class Tool:
    name: ToolName
    description: str
    arguments: type[Arguments]
    run: Handler
    choices: Mapping[str, Sequence[str]] = field(default_factory=dict)
    """The values that an argument can have in this run."""

    def spec(self) -> ToolSpec:
        schema = self.arguments.model_json_schema()
        properties: JsonObject = {
            name: {key: value for key, value in values.items() if key != "title"}
            | ({"enum": list(self.choices[name])} if name in self.choices else {})
            for name, values in schema["properties"].items()
        }
        parameters: JsonObject = {
            "type": "object",
            "properties": properties,
            "required": schema.get("required", []),
        }
        return ToolSpec(self.name, self.description, parameters)

    def read(self, raw: JsonObject) -> Arguments:
        """The arguments, or a problem that names the wrong ones without repeating them."""
        try:
            arguments = self.arguments.model_validate(raw)
        except ValidationError as error:
            known = self.arguments.model_fields
            wrong = {str(e["loc"][0]) for e in error.errors() if e["loc"]}
            parts = [f"wrong or missing: {', '.join(sorted(wrong & set(known)))}"]
            if wrong - set(known):
                parts.append("some arguments do not exist")
            detail = "; ".join(part for part in parts if not part.endswith(": "))
            raise ToolRefusedError(
                f"Invalid arguments ({detail}). {self.name} takes: {', '.join(known)}."
            ) from None
        for name, values in self.choices.items():
            value = getattr(arguments, name)
            if value not in values:
                raise ToolRefusedError(f"{name} must be one of: {', '.join(values)}.")
        return arguments


class Toolbox:
    """The tools that one run may use, and what they did."""

    def __init__(
        self,
        request: TriageRequest,
        ticket: Ticket,
        api: TicketFlowApi,
        retriever: Retriever | None,
        trace: Trace,
    ) -> None:
        self._request = request
        self._ticket = ticket
        self._api = api
        self._retriever = retriever
        self._trace = trace
        self._found: dict[int, UUID] = {}
        """The other tickets that a search found: the only ones the model can read."""
        self._calls: set[str] = set()
        self._assignees = self._possible_assignees()
        self.sources: dict[UUID, Passage] = {}
        self.proposals: list[Proposal] = []
        self.tools: dict[str, Tool] = {
            tool.name: tool for tool in self._offered() if tool.name in request.tools
        }

    @property
    def read_other_tickets(self) -> bool:
        """Whether the model saw text of other tickets, which it could repeat (R-017-2)."""
        return bool(self._found)

    async def call(self, call: ToolCall) -> ToolResult:
        """Runs one call. A ToolRefusedError is for the model; a RunError ends the run."""
        tool = self.tools.get(call.name)
        if tool is None:
            raise ToolRefusedError(
                f"There is no tool with that name. The tools are: {', '.join(self.tools)}."
            )
        key = json.dumps([call.name, call.arguments], sort_keys=True, default=str)
        if key in self._calls:
            raise ToolRefusedError("You already made this exact call. Use its result, or finish.")
        arguments = tool.read(call.arguments)
        self._calls.add(key)
        try:
            return await tool.run(arguments)
        except ApiError as error:
            if error.code == "access_denied":
                # The token no longer works, or its person is no longer support staff.
                raise RunError(error.code, f"The TicketFlow API {error.reason}.") from None
            raise ToolRefusedError(f"It could not be read: the API {error.reason}.") from None
        except RetrievalError:
            raise ToolRefusedError("The knowledge base could not be searched.") from None
        except ModelError as error:
            raise ToolRefusedError(
                f"The knowledge base could not be searched: the model {error.reason}."
            ) from None

    def _offered(self) -> list[Tool]:
        """What makes sense for the ticket as it is, and for what its person may do with it."""
        actions = self._ticket.actions
        tools = [
            Tool(
                "find_similar_tickets",
                "Find other tickets about the same problem as this one, solved ones included.",
                NoArguments,
                self._find_similar,
            ),
            Tool(
                "search_tickets",
                "Find other tickets, solved ones included, by words in their title.",
                TicketSearchArguments,
                self._search_tickets,
            ),
            Tool(
                "get_ticket_details",
                "Read another ticket: its description and latest messages.",
                TicketArguments,
                self._details,
            ),
            Tool(
                "get_ticket_history",
                "Read what changed on a ticket, oldest first.",
                HistoryArguments,
                self._history,
            ),
            Tool(
                "search_knowledge_base",
                "Search the articles on how support solves problems.",
                KnowledgeSearchArguments,
                self._search_knowledge,
            ),
            Tool(
                "add_internal_note",
                "Propose an internal note for support, with a solution that you found in an "
                "article or in another ticket. Never repeat this ticket.",
                NoteArguments,
                self._note,
            ),
        ]
        # The API offers it only when a GitHub repository is configured and the ticket has no issue.
        tools.append(
            Tool(
                "create_github_issue",
                "Propose an issue for the developers of the company's own software. People outside "
                "the company may read it. Only for a fault that they must fix in the code.",
                IssueArguments,
                self._issue,
            )
        )
        if actions.classify:
            tools += [
                Tool(
                    "classify_ticket",
                    "Propose this ticket's category and priority.",
                    ClassifyArguments,
                    self._classify,
                    {"category": self._request.categories, "priority": PRIORITIES},
                ),
                Tool(
                    "escalate_ticket",
                    "Propose to make this ticket Urgent, with a note that says why. Only for a "
                    "security incident or when many people cannot work.",
                    EscalateArguments,
                    self._escalate,
                ),
            ]
        if self._assignees:
            options = ", ".join(
                f"{name} ({count} open)" for name, (_, count) in self._assignees.items()
            )
            tools.append(
                Tool(
                    "assign_ticket",
                    f"Propose who works on this ticket. {SELF} is the person who asked you. "
                    f"Tickets each one has: {options}.",
                    AssignArguments,
                    self._assign,
                    {"assignee": tuple(self._assignees)},
                )
            )
        if actions.transitions:
            commented = [t.status for t in actions.transitions if t.requires_comment]
            needs = (
                f" It needs a comment for the requester when it is {' or '.join(commented)}."
                if commented
                else " It takes no comment."
            )
            tools.append(
                Tool(
                    "update_ticket_status",
                    f"Propose a new status for this ticket.{needs}",
                    StatusArguments,
                    self._status,
                    {"status": tuple(t.status for t in actions.transitions)},
                )
            )
        return tools

    def _possible_assignees(self) -> dict[str, tuple[UUID, int]]:
        """By a name that says nothing about the person: the model only sees how busy each is."""
        actions = self._ticket.actions
        names: dict[str, tuple[UUID, int]] = {}
        others = 0
        for person in self._request.assignees:
            if not person.started_run:
                others += 1
            if person.id == self._ticket.assignee_id:
                continue
            if actions.assign or (actions.take and person.started_run):
                name = SELF if person.started_run else f"agent-{others}"
                names[name] = (person.id, person.open_tickets)
        return names

    async def _find_similar(self, _: NoArguments) -> ToolResult:
        similar = await self._api.similar_tickets(self._ticket.id, limit=TICKETS_FOUND)
        self._found |= {ticket.number: ticket.id for ticket in similar.items}
        output = SimilarTickets(
            tickets=[
                SimilarTicket(
                    number=ticket.number,
                    title=ticket.title,
                    status=ticket.status,
                    category=ticket.category_name,
                )
                for ticket in similar.items
            ]
        )
        return ToolResult(output, similar_summary(similar))

    async def _search_tickets(self, arguments: TicketSearchArguments) -> ToolResult:
        query = _cleaned(arguments.query, "query", QUERY_MAX_LENGTH)
        # The API looks for the whole text in the titles, so words are tried when it finds nothing.
        words = sorted({w for w in query.split() if len(w) > 3 and w != query}, key=len)[::-1]
        for text in [query, *words[:3]]:
            page = await self._api.search_tickets(text, limit=TICKETS_FOUND + 1)
            found = [t for t in page if t.id != self._ticket.id][:TICKETS_FOUND]
            if found:
                break
        self._found |= {ticket.number: ticket.id for ticket in found}
        output = FoundTickets(
            tickets=[
                FoundTicket(
                    number=ticket.number,
                    title=ticket.title,
                    status=ticket.status,
                    priority=ticket.priority,
                    category=ticket.category_name,
                )
                for ticket in found
            ]
        )
        numbers = ", ".join(f"#{ticket.number}" for ticket in found)
        return ToolResult(
            output,
            f'Searched the tickets for "{text}": found {numbers}.'
            if found
            else f'Searched the tickets for "{text}": found no other ticket.',
        )

    async def _details(self, arguments: TicketArguments) -> ToolResult:
        if arguments.number == self._ticket.number:
            # Read once, so what the run proposes is about one version of it.
            raise ToolRefusedError("You already have it: it is this ticket, in the first message.")
        ticket_id = self._known(arguments.number)
        ticket = await self._api.ticket(ticket_id)
        comments = await self._api.comments(ticket_id)
        output = TicketDetails(
            number=ticket.number,
            title=ticket.title,
            status=ticket.status,
            priority=ticket.priority,
            category=ticket.category.name,
            description=clip(ticket.description, 800),
            latest_messages=[Said(**message) for message in said(comments[-3:], 400)],
        )
        return ToolResult(output, f"Read ticket #{ticket.number} and its latest messages.")

    async def _history(self, arguments: HistoryArguments) -> ToolResult:
        own = arguments.number == self._ticket.number
        ticket_id = self._ticket.id if own else self._known(arguments.number)
        events = await self._api.history(ticket_id)
        output = History(
            changes=[
                Change(
                    at=event.occurred_at,
                    change=event.event_type,
                    # An assignee's values are names.
                    old=anonymous(event.old_value, event.event_type),
                    new=anonymous(event.new_value, event.event_type),
                )
                for event in events[-15:]
            ]
        )
        return ToolResult(output, f"Read the history of ticket #{arguments.number}.")

    def _known(self, number: int) -> UUID:
        if number not in self._found:
            raise ToolRefusedError("You found no ticket with that number.")
        return self._found[number]

    async def _search_knowledge(self, arguments: KnowledgeSearchArguments) -> ToolResult:
        query = _cleaned(arguments.query, "query", QUERY_MAX_LENGTH)
        if self._retriever is None:
            raise ToolRefusedError("The knowledge base is not available.")
        found = await self._retriever.search(
            query, self._request.audiences, top_k=PASSAGES_FOUND, record=self._trace.record
        )
        kept: list[Passage] = []
        for passage in found:
            if passage.chunk_id in self.sources or len(self.sources) < MAX_SOURCES:
                self.sources[passage.chunk_id] = passage
                kept.append(passage)
        output = FoundPassages(
            passages=[
                FoundPassage(
                    document=passage.title,
                    section=passage.heading,
                    audience=passage.audience,
                    text=clip(passage.text, 900),
                )
                for passage in kept
            ]
        )
        titles = ", ".join(dict.fromkeys(passage.title for passage in kept))
        return ToolResult(
            output,
            f'Searched the knowledge base for "{query}": found {titles}.'
            if kept
            else f'Searched the knowledge base for "{query}": found nothing similar enough.',
        )

    async def _classify(self, arguments: ClassifyArguments) -> ToolResult:
        category, priority = arguments.category, arguments.priority
        if (category, priority) == (self._ticket.category.name, self._ticket.priority):
            raise ToolRefusedError("The ticket already has that category and priority.")
        if priority != "Urgent" and any(p.kind == "escalate" for p in self.proposals):
            raise ToolRefusedError("You proposed to escalate it, so its priority is Urgent.")
        return self._propose(
            "classify",
            {"category": category, "priority": priority},
            arguments.reason,
            f"Proposed to classify the ticket as {category}, {priority}.",
        )

    async def _assign(self, arguments: AssignArguments) -> ToolResult:
        person, _ = self._assignees[arguments.assignee]
        whom = (
            "the person who started the run" if arguments.assignee == SELF else arguments.assignee
        )
        return self._propose(
            "assign",
            {"assigneeId": str(person)},
            arguments.reason,
            f"Proposed to assign the ticket to {whom}.",
        )

    async def _status(self, arguments: StatusArguments) -> ToolResult:
        [transition] = [t for t in self._ticket.actions.transitions if t.status == arguments.status]
        payload: dict[str, Any] = {"status": transition.status}
        if transition.requires_comment:
            payload["comment"] = _safe(arguments.comment, "comment", TEXT_MAX_LENGTH)
        elif arguments.comment.strip():
            raise ToolRefusedError(
                f"Changing to {transition.status} takes no comment. Leave the comment out."
            )
        return self._propose(
            "status",
            payload,
            arguments.reason,
            f"Proposed to change the status to {transition.status}"
            + (", with a comment for the requester." if transition.requires_comment else "."),
        )

    async def _note(self, arguments: NoteArguments) -> ToolResult:
        body = _safe(arguments.body, "body", TEXT_MAX_LENGTH)
        return self._propose(
            "internal_note", {"body": body}, arguments.reason, "Proposed an internal note."
        )

    async def _issue(self, arguments: IssueArguments) -> ToolResult:
        # The API takes the names and secrets out, adds the marker, and says which repository.
        return self._propose(
            "github_issue",
            {
                "title": _safe(arguments.title, "title", ISSUE_TITLE_MAX_LENGTH),
                "body": _safe(arguments.body, "body", ISSUE_BODY_MAX_LENGTH),
            },
            arguments.reason,
            "Proposed a GitHub issue.",
        )

    async def _escalate(self, arguments: EscalateArguments) -> ToolResult:
        reason = _safe(arguments.reason, "reason", REASON_MAX_LENGTH)
        # Escalating sets the priority to Urgent, so the agent must have judged it so.
        # _classify checks the other order.
        judged = [p.payload["priority"] for p in self.proposals if p.kind == "classify"]
        priority = judged[0] if judged else self._ticket.priority
        if priority != "Urgent":
            raise ToolRefusedError(
                "Only an Urgent ticket is escalated. "
                + (f"You proposed the priority {priority}." if judged else ESCALATE_HINT)
            )
        return self._propose(
            "escalate", {"reason": reason}, reason, "Proposed to escalate the ticket."
        )

    def _propose(
        self, kind: ProposalKind, payload: dict[str, Any], reason: str, summary: str
    ) -> ToolResult:
        rationale = _safe(reason, "reason", REASON_MAX_LENGTH)
        if any(proposal.kind == kind for proposal in self.proposals):
            raise ToolRefusedError("You already proposed that kind of action. Go on, or finish.")
        self.proposals.append(
            Proposal(kind=kind, ticket_id=self._ticket.id, payload=payload, rationale=rationale)
        )
        return ToolResult(Proposed(), summary)


def said(comments: Sequence[Comment], limit: int) -> list[dict[str, str]]:
    """Messages for the model: who wrote each one, without names."""
    return [
        {
            "by": "requester" if comment.by_requester else "support",
            "text": clip(comment.body, limit),
        }
        for comment in comments
    ]


def clip(text: str, limit: int) -> str:
    return text if len(text) <= limit else text[: limit - 3].rstrip() + "..."


def anonymous(value: str | None, event_type: str) -> str | None:
    """A value of the history, without the name of who was assigned."""
    return "someone" if value is not None and event_type == "AssigneeChanged" else value


def _cleaned(text: str, name: str, limit: int) -> str:
    text = normalize(text)
    if not text or len(text) > limit:
        raise ToolRefusedError(f"{name} must have 1 to {limit} characters.")
    return text


def _safe(text: str, name: str, limit: int) -> str:
    text = _cleaned(text, name, limit)
    if asks_for_a_secret(text):
        raise ToolRefusedError(
            f"{name} asks for or sends a password or a sign-in code. Support never needs one: "
            "write it without that."
        )
    return text
