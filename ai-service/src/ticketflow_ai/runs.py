"""What POST /v1/runs receives and answers, and the trace each run keeps as it goes (AD-11).

A run that fails for a reason of its own, such as a model that does not answer, is still answered
with 200: its status says it failed, and its trace and model calls say how far it got. The
TicketFlow API turns the error code into a fixed message, so no free text of this service reaches
an error it stores.
"""

import asyncio
import time
from collections.abc import Callable, Iterator, Sequence
from contextlib import contextmanager
from dataclasses import dataclass
from typing import Annotated, Any, Literal, cast
from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field, RootModel
from pydantic.alias_generators import to_camel

from .api_client import ApiError, ApiErrorCode
from .llm.base import ChatModel
from .llm.errors import ModelError
from .llm.types import ChatResult, JsonObject, Message, ToolSpec, Usage
from .retrieval import Audience

ModelErrorCode = Literal[
    "model_unavailable",
    "model_timeout",
    "model_rejected",
    "model_input_too_long",
    "model_output_invalid",
]

ErrorCode = Literal[
    ApiErrorCode,
    ModelErrorCode,
    "knowledge_base_unavailable",
    "timeout",
    "agent_limit_reached",
]
"""The codes the TicketFlow API knows (its AiRunErrors). A new one needs a message there first."""

StepKind = Literal["deterministic", "model"]

NAME_MAX_LENGTH = 100
SUMMARY_MAX_LENGTH = 1000
"""The API's column sizes for a step."""


class Wire(BaseModel):
    """camelCase on the wire, as the TicketFlow API's JSON."""

    model_config = ConfigDict(
        alias_generator=to_camel, populate_by_name=True, frozen=True, extra="forbid"
    )


QUESTION_MAX_LENGTH = 500


class _RunRequest(Wire):
    run_id: UUID
    audiences: list[Audience] = Field(min_length=1, max_length=2)
    """What the run may read in the knowledge base, from the role of its person (AD-04)."""
    time_limit_seconds: float = Field(gt=0, le=1800)
    """The run ends as `timeout` after this long, and stops calling the model."""


class AnalyzeRequest(_RunRequest):
    kind: Literal["analyze"]
    ticket_id: UUID
    categories: list[Annotated[str, Field(min_length=1, max_length=60)]] = Field(
        min_length=1, max_length=100
    )
    """The names of the active categories: the model suggests one of them."""


class AnswerRequest(_RunRequest):
    kind: Literal["answer"]
    question: str = Field(min_length=1, max_length=QUESTION_MAX_LENGTH)


ToolName = Literal[
    "find_similar_tickets",
    "search_tickets",
    "get_ticket_details",
    "get_ticket_history",
    "search_knowledge_base",
    "classify_ticket",
    "assign_ticket",
    "update_ticket_status",
    "add_internal_note",
    "escalate_ticket",
    "create_github_issue",
]


class Assignee(Wire):
    """Someone who can work on tickets. The model never sees who they are."""

    id: UUID
    open_tickets: int = Field(ge=0)
    started_run: bool


class TriageRequest(_RunRequest):
    kind: Literal["triage"]
    ticket_id: UUID
    categories: list[Annotated[str, Field(min_length=1, max_length=60)]] = Field(
        min_length=1, max_length=100
    )
    assignees: list[Assignee] = Field(max_length=20)
    tools: list[ToolName] = Field(min_length=1)
    """What the person's role may use (AD-08). The run registers no other tool."""


class RunRequest(
    RootModel[
        Annotated[AnalyzeRequest | AnswerRequest | TriageRequest, Field(discriminator="kind")]
    ]
):
    """One run of any kind."""


ProposalKind = Literal["classify", "assign", "status", "internal_note", "escalate", "github_issue"]


class Proposal(Wire):
    """An action for a person to decide (AD-07). The API checks it again before storing it."""

    kind: ProposalKind
    ticket_id: UUID
    """The run's own ticket, always: the model never says which."""
    payload: dict[str, Any]
    rationale: str


class Step(Wire):
    kind: StepKind
    """Deterministic steps are code; model steps are the model's decisions."""
    name: str
    summary: str
    duration_ms: float


class LlmCallRecord(Wire):
    """One model call's usage (AD-09): never its prompt or its answer."""

    provider: str
    model: str
    purpose: str
    input_tokens: int
    output_tokens: int
    latency_ms: float
    attempts: int
    cost: float
    """In US dollars."""
    error: ModelErrorCode | None = None
    """Why the call failed. Its tokens are then those the provider reported, or 0."""

    @classmethod
    def of(cls, usage: Usage) -> "LlmCallRecord":
        return cls(
            provider=usage.provider,
            model=usage.model,
            purpose=usage.purpose,
            input_tokens=usage.input_tokens,
            output_tokens=usage.output_tokens,
            latency_ms=round(usage.latency_ms, 3),
            attempts=usage.attempts,
            cost=float(usage.cost),
            error=cast(ModelErrorCode | None, usage.error),
        )


class RunAnswer(Wire):
    status: Literal["succeeded", "failed"]
    result: dict[str, Any] | None
    error_code: ErrorCode | None
    steps: list[Step]
    llm_calls: list[LlmCallRecord]
    ticket_version: int | None = None
    """Of the ticket when the run first read it. Only for runs that propose actions."""
    proposals: list[Proposal] = []


class RunError(Exception):
    """Ends the run as failed. The summary describes the failure in the step where it happened."""

    def __init__(self, code: ErrorCode, summary: str) -> None:
        super().__init__(summary)
        self.code = code
        self.summary = summary


@dataclass(slots=True)
class OpenStep:
    summary: str = ""
    """What the step did, for people: set before the step ends."""


def model_error_code(error: ModelError) -> ErrorCode:
    return cast(ModelErrorCode, error.code)


class Trace:
    """The steps and model calls of one run, in order."""

    def __init__(self, clock: Callable[[], float] = time.perf_counter) -> None:
        self._clock = clock
        self.steps: list[Step] = []
        self.calls: list[LlmCallRecord] = []

    def record(self, usage: Usage) -> None:
        self.calls.append(LlmCallRecord.of(usage))

    async def chat(
        self,
        model: ChatModel,
        messages: Sequence[Message],
        *,
        purpose: str,
        tools: Sequence[ToolSpec] = (),
        output_schema: JsonObject | None = None,
    ) -> ChatResult:
        """Calls the model and records the call, whether it answers or fails (AD-09). One that the
        run's time limit cuts short is not recorded: nobody knows what it used."""
        started = self._clock()
        try:
            reply = await model.chat(
                messages, purpose=purpose, tools=tools, output_schema=output_schema
            )
        except ModelError as error:
            self.record(error.failed_usage(purpose, (self._clock() - started) * 1000))
            raise
        self.record(reply.usage)
        return reply

    @contextmanager
    def step(self, name: str, kind: StepKind) -> Iterator[OpenStep]:
        """Times the block and records it as a step. A failure of the API or of the model ends the
        run: the step records why, and RunError carries the code."""
        step = OpenStep()
        started = self._clock()
        try:
            yield step
        except RunError as failure:
            self._add(name, kind, failure.summary, started)
            raise
        except ApiError as error:
            summary = f"The TicketFlow API {error.reason}."
            self._add(name, kind, summary, started)
            raise RunError(error.code, summary) from None
        except ModelError as error:
            summary = f"The model {error.model} {error.reason}."
            self._add(name, kind, summary, started)
            raise RunError(model_error_code(error), summary) from None
        except asyncio.CancelledError:
            # The run's time limit, or the service stopping.
            self._add(name, kind, "Stopped before it finished.", started)
            raise
        self._add(name, kind, step.summary, started)

    def _add(self, name: str, kind: StepKind, summary: str, started: float) -> None:
        self.steps.append(
            Step(
                kind=kind,
                name=name[:NAME_MAX_LENGTH],
                summary=summary[:SUMMARY_MAX_LENGTH],
                duration_ms=round(max(0.0, (self._clock() - started) * 1000), 3),
            )
        )
