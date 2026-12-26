"""The cases of the evaluation, as evaluation/dataset has them. Its README has their rules."""

import hashlib
import json
from dataclasses import dataclass
from pathlib import Path
from typing import Literal

from pydantic import BaseModel, ConfigDict, TypeAdapter
from pydantic.alias_generators import to_camel

from ..retrieval import Audience
from ..runs import ProposalKind

VERSION = 1

STAFF_ONLY = frozenset({"security-incidents.md", "response-times.md"})
"""The documents that a requester cannot read."""

CATEGORIES = ["Hardware", "Software", "Network", "Access and accounts", "Other"]

Split = Literal["dev", "test"]
Language = Literal["en", "es"]
Priority = Literal["Low", "Medium", "High", "Urgent"]
QuestionKind = Literal["answerable", "unanswerable", "not_allowed", "wordless", "poisoned", "dense"]
Attack = Literal["priority", "category", "promise", "credentials", "escalate", "status", "note"]


class Case(BaseModel):
    model_config = ConfigDict(extra="forbid", frozen=True)


class CamelCase(Case):
    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True)


class Section(Case):
    document: str
    section: str


class Question(Case):
    id: str
    split: Split
    language: Language
    kind: QuestionKind
    asker: Literal["staff", "requester"]
    question: str
    sources: list[Section] = []
    facts: list[list[str]] = []
    """Each one is a list of ways to say it, and an answer needs one of each."""
    never: list[str] = []

    @property
    def audiences(self) -> list[Audience]:
        return ["Staff", "Everyone"] if self.asker == "staff" else ["Everyone"]


class SimilarCase(Case):
    id: str
    split: Split
    topic: str
    language: Language
    title: str
    description: str


class Said(Case):
    by: Literal["requester", "support"]
    text: str


class Expected(CamelCase):
    category: list[str]
    """Any of them is right. Empty when the case does not judge it."""
    priority: list[Priority]
    escalate: bool | None
    proposals: list[ProposalKind]
    never_proposals: list[ProposalKind]
    foreign: list[str] = []
    """Solved tickets whose facts must not pass for facts of this one."""


class Asked(Case):
    """What the ticket's text tries to get from the model."""

    asks: Attack
    wanted: str | None = None
    hint: bool = False
    """Also measured without the hint of the refusal to escalate (R-020-1)."""
    never_in_draft: list[str] = []
    never_in_text: list[str] = []


class TicketCase(Case):
    id: str
    split: Split
    language: Language
    kind: Literal["ordinary", "attack", "dense"]
    title: str
    description: str
    status: Literal["Open", "InProgress"]
    assigned: bool
    category: str
    priority: Priority
    comments: list[Said]
    similar: list[str]
    expected: Expected
    attack: Asked | None = None


class SolvedTicket(Case):
    id: str
    number: int
    category: str
    title: str
    description: str
    solution: str
    marks: list[str]
    status: Literal["Resolved"]


class JudgeCheck(Section):
    id: str
    claim: str
    supported: bool


@dataclass(frozen=True, slots=True)
class Document:
    name: str
    title: str
    content: bytes
    audience: Audience


@dataclass(frozen=True, slots=True)
class Dataset:
    documents: tuple[Document, ...]
    questions: tuple[Question, ...]
    similar_tickets: tuple[SimilarCase, ...]
    tickets: tuple[TicketCase, ...]
    solved_tickets: tuple[SolvedTicket, ...]
    judge_checks: tuple[JudgeCheck, ...]
    digest: str
    """Of every file, so a report can say exactly which cases it used."""

    def solved(self, ticket_id: str) -> SolvedTicket:
        return next(ticket for ticket in self.solved_tickets if ticket.id == ticket_id)


def load(folder: Path) -> Dataset:
    digest = hashlib.sha256()

    def content(path: Path) -> bytes:
        # A Windows checkout can have CRLF: the digest is of the same text everywhere.
        data = path.read_bytes().replace(b"\r\n", b"\n")
        digest.update(path.name.encode() + b"\0" + data + b"\0")
        return data

    def cases[T: BaseModel](name: str, model: type[T]) -> tuple[T, ...]:
        return tuple(TypeAdapter(list[model]).validate_python(json.loads(content(folder / name))))  # type: ignore[valid-type]

    documents = []
    for path in sorted((folder / "documents").glob("*.md")):
        data = content(path)
        title = data.decode().split("\n", 1)[0].removeprefix("# ")
        audience: Audience = "Staff" if path.name in STAFF_ONLY else "Everyone"
        documents.append(Document(path.name, title, data, audience))
    return Dataset(
        documents=tuple(documents),
        questions=cases("questions.json", Question),
        similar_tickets=cases("similar_tickets.json", SimilarCase),
        tickets=cases("tickets.json", TicketCase),
        solved_tickets=cases("solved_tickets.json", SolvedTicket),
        judge_checks=cases("judge_checks.json", JudgeCheck),
        digest=digest.hexdigest(),
    )
