"""The scripted tool-calling scenario of the smoke command (R-001-10).

Six short cases, each measured in two modes:

- `native`: Ollama's own tool calling, with the tools' JSON schemas;
- `structured`: AD-11's fallback, a "next action" whose JSON schema makes the action an enum of the
  tools, plus `final_answer`.

The tools are AD-11's read tools, as a model sees them. The tickets and their data are synthetic.
"""

import json
from collections.abc import Callable, Sequence
from dataclasses import dataclass
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, ValidationError

from ..llm import ChatModel, JsonObject, Message, ModelError, ToolCall, ToolSpec, Usage

Mode = Literal["native", "structured"]
MODES: tuple[Mode, ...] = ("native", "structured")

Outcome = Literal[
    "correct",
    "wrong_tool",
    "invalid_arguments",
    "wrong_arguments",
    "no_call",
    "unexpected_call",
    "invalid_output",
    "error",
]

FINAL_ANSWER = "final_answer"
PURPOSE = "smoke"

TicketStatus = Literal["Open", "InProgress", "WaitingForRequester", "Resolved", "Closed"]


class Arguments(BaseModel):
    model_config = ConfigDict(extra="forbid", strict=True)


class TicketArguments(Arguments):
    ticket_id: str = Field(min_length=1, description="The ticket's ID, a GUID.")


class TicketSearchArguments(Arguments):
    query: str = Field(min_length=1, description="Words to look for in titles and descriptions.")
    status: TicketStatus | None = Field(default=None, description="Only tickets with this status.")


class KnowledgeSearchArguments(Arguments):
    query: str = Field(min_length=1, description="Words to look for in the articles.")


class FinalAnswerArguments(Arguments):
    answer: str = Field(min_length=1)


@dataclass(frozen=True, slots=True)
class Tool:
    name: str
    description: str
    arguments: type[Arguments]

    def spec(self) -> ToolSpec:
        return ToolSpec(self.name, self.description, self.arguments.model_json_schema())


TOOLS = (
    Tool(
        "get_ticket_details",
        "Get a ticket's title, description, status and priority.",
        TicketArguments,
    ),
    Tool("get_ticket_history", "Get the changes made to a ticket, oldest first.", TicketArguments),
    Tool(
        "search_tickets",
        "Search tickets by words in their title or description.",
        TicketSearchArguments,
    ),
    Tool("search_knowledge_base", "Search the knowledge-base articles.", KnowledgeSearchArguments),
)
_ARGUMENTS: dict[str, type[Arguments]] = {tool.name: tool.arguments for tool in TOOLS}
_ARGUMENTS[FINAL_ANSWER] = FinalAnswerArguments

Check = Callable[[Arguments], bool]


def _is_ticket(ticket_id: str) -> Check:
    def check(arguments: Arguments) -> bool:
        return isinstance(arguments, TicketArguments) and arguments.ticket_id == ticket_id

    return check


def _mentions(*words: str) -> Check:
    """The query holds one of the words, ignoring case."""

    def check(arguments: Arguments) -> bool:
        query = getattr(arguments, "query", None)
        return isinstance(query, str) and any(word in query.casefold() for word in words)

    return check


def _open_tickets_about(word: str) -> Check:
    def check(arguments: Arguments) -> bool:
        return (
            isinstance(arguments, TicketSearchArguments)
            and word in arguments.query.casefold()
            and arguments.status == "Open"
        )

    return check


def _anything(arguments: Arguments) -> bool:
    return True


@dataclass(frozen=True, slots=True)
class PriorStep:
    """A tool call that the conversation already holds, with its result."""

    call: ToolCall
    result: JsonObject


@dataclass(frozen=True, slots=True)
class Case:
    name: str
    request: str
    expected_tool: str | None
    """None when the right move is to answer without a tool."""
    check: Check = _anything
    """What the arguments of the expected call must say, once they follow the tool's schema."""
    prior: PriorStep | None = None


TICKET_A = "0f8e6d2a-4b1c-4e7a-9d3f-5a6b7c8d9e01"
TICKET_B = "7a1b2c3d-5e6f-4a8b-9c0d-1e2f3a4b5c6d"
TICKET_C = "c4d5e6f7-8a9b-4c1d-8e2f-3a4b5c6d7e8f"

CASES = (
    Case(
        "ticket details",
        f"Show me the details of ticket {TICKET_A}.",
        "get_ticket_details",
        _is_ticket(TICKET_A),
    ),
    Case(
        "ticket history",
        f"What has changed on ticket {TICKET_B} since it was opened?",
        "get_ticket_history",
        _is_ticket(TICKET_B),
    ),
    Case(
        "ticket search",
        "Find the open tickets about VPN disconnections.",
        "search_tickets",
        _open_tickets_about("vpn"),
    ),
    Case(
        "knowledge-base search",
        "Is there a knowledge-base article about resetting a forgotten password?",
        "search_knowledge_base",
        _mentions("password"),
    ),
    Case(
        "second step",
        f"Ticket {TICKET_C} is about a printer. Read the ticket, then look for a fix in the "
        "knowledge base.",
        "search_knowledge_base",
        _mentions("e-104", "printer"),
        PriorStep(
            ToolCall("get_ticket_details", {"ticket_id": TICKET_C}),
            {
                "title": "Printer shows error E-104",
                "description": "The printer on floor 2 shows error E-104 after a paper jam.",
                "status": "Open",
                "priority": "Medium",
            },
        ),
    ),
    Case("no tool needed", "Thanks, that is all I needed.", None),
)

_INTRODUCTION = (
    "You are the support assistant of TicketFlow, a help-desk application, and you help "
    "support agents."
)

NATIVE_PROMPT = (
    f"{_INTRODUCTION} When you need a ticket, its history, other tickets or knowledge-base "
    "articles, call a tool. Call one tool at a time. When no tool is needed, answer in one short "
    "sentence."
)


def structured_prompt() -> str:
    lines = [
        _INTRODUCTION,
        "Choose the next action, and reply with one JSON object: "
        '{"action": ..., "arguments": {...}}.',
        "The actions, each with the JSON schema of its arguments:",
    ]
    lines += [
        f"- {tool.name}: {tool.description} Arguments: {json.dumps(tool.spec().parameters)}"
        for tool in TOOLS
    ]
    lines.append(
        f"- {FINAL_ANSWER}: Answer the agent in one short sentence, when no tool is needed. "
        'Arguments: {"answer": "..."}'
    )
    return "\n".join(lines)


def structured_schema() -> JsonObject:
    """AD-11's fallback: the action is an enum of the tools, plus the final answer."""
    return {
        "type": "object",
        "properties": {
            "action": {"type": "string", "enum": [*(tool.name for tool in TOOLS), FINAL_ANSWER]},
            "arguments": {"type": "object"},
        },
        "required": ["action", "arguments"],
    }


def conversation(case: Case, mode: Mode) -> list[Message]:
    system = NATIVE_PROMPT if mode == "native" else structured_prompt()
    messages = [Message("system", system), Message("user", case.request)]
    if case.prior is not None:
        call, result = case.prior.call, json.dumps(case.prior.result)
        if mode == "native":
            messages += [
                Message("assistant", "", tool_calls=(call,)),
                Message("tool", result, tool_name=call.name),
            ]
        else:
            action = json.dumps({"action": call.name, "arguments": call.arguments})
            messages += [
                Message("assistant", action),
                Message("user", f"Result of {call.name}: {result}"),
            ]
    return messages


def parse_arguments(call: ToolCall) -> Arguments | None:
    """The call's arguments, when its name is known and they follow the schema."""
    model = _ARGUMENTS.get(call.name)
    if model is None:
        return None
    try:
        return model.model_validate(call.arguments)
    except ValidationError:
        return None


def parse_action(content: str) -> ToolCall | None:
    """The structured mode's action, or None when the content is not one."""
    try:
        action = json.loads(content)
    except json.JSONDecodeError:
        return None
    if not isinstance(action, dict):
        return None
    name, arguments = action.get("action"), action.get("arguments")
    if not isinstance(name, str) or not isinstance(arguments, dict):
        return None
    return ToolCall(name, arguments)


def judge(case: Case, calls: Sequence[ToolCall]) -> Outcome:
    """Judges the first call, which is the one an agent loop runs first. A final answer is either no
    call at all, or the structured mode's `final_answer` action."""
    first = calls[0] if calls else None
    if first is None or first.name == FINAL_ANSWER:
        if case.expected_tool is not None:
            return "no_call"
        if first is not None and parse_arguments(first) is None:
            return "invalid_arguments"
        return "correct"
    if case.expected_tool is None:
        return "unexpected_call"
    if first.name != case.expected_tool:
        return "wrong_tool"
    arguments = parse_arguments(first)
    if arguments is None:
        return "invalid_arguments"
    return "correct" if case.check(arguments) else "wrong_arguments"


@dataclass(frozen=True, slots=True)
class CaseResult:
    case: str
    outcome: Outcome
    calls: tuple[str, ...]
    """The names of the tools called, `final_answer` excluded."""
    valid_calls: int
    """How many of those calls name a known tool and follow its schema."""
    usage: Usage | None
    error: str | None = None


async def run_case(model: ChatModel, case: Case, mode: Mode) -> CaseResult:
    try:
        if mode == "native":
            tools = [tool.spec() for tool in TOOLS]
            result = await model.chat(conversation(case, mode), purpose=PURPOSE, tools=tools)
        else:
            result = await model.chat(
                conversation(case, mode), purpose=PURPOSE, output_schema=structured_schema()
            )
    except ModelError as error:
        return CaseResult(case.name, "error", (), 0, None, error.reason)

    if mode == "native":
        calls = list(result.tool_calls)
    else:
        action = parse_action(result.content)
        if action is None:
            return CaseResult(case.name, "invalid_output", (), 0, result.usage)
        calls = [action]

    tool_calls = [call for call in calls if call.name != FINAL_ANSWER]
    valid = sum(1 for call in tool_calls if parse_arguments(call) is not None)
    names = tuple(call.name for call in tool_calls)
    return CaseResult(case.name, judge(case, calls), names, valid, result.usage)
