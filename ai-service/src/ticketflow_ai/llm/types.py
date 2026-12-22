"""What goes into a model call and what comes out of it (AD-09)."""

from dataclasses import dataclass
from decimal import Decimal
from typing import Any, Literal

Role = Literal["system", "user", "assistant", "tool"]

JsonObject = dict[str, Any]


@dataclass(frozen=True, slots=True)
class ToolCall:
    """A call the model asks for. The caller validates it before running anything (AD-08)."""

    name: str
    arguments: JsonObject


@dataclass(frozen=True, slots=True)
class Message:
    role: Role
    content: str
    tool_calls: tuple[ToolCall, ...] = ()
    """Assistant messages only: the calls the model asked for."""
    tool_name: str | None = None
    """Tool messages only: the tool whose result this is."""


@dataclass(frozen=True, slots=True)
class ToolSpec:
    """A tool the model may call. `parameters` is the JSON schema of its arguments."""

    name: str
    description: str
    parameters: JsonObject


@dataclass(frozen=True, slots=True)
class Usage:
    """What one call cost: recorded for every call (AD-09)."""

    provider: str
    model: str
    purpose: str
    """What the call was for, such as "analysis" or "smoke", chosen by the caller."""
    input_tokens: int
    output_tokens: int
    latency_ms: float
    """From the first attempt to the answer, retries and their waits included."""
    attempts: int
    cost: Decimal = Decimal(0)
    """In US dollars. Only providers with configured prices have one: local models cost nothing."""


@dataclass(frozen=True, slots=True)
class ChatResult:
    content: str
    tool_calls: tuple[ToolCall, ...]
    usage: Usage


@dataclass(frozen=True, slots=True)
class EmbeddingResult:
    vectors: tuple[tuple[float, ...], ...]
    """One vector per text, in the order of the texts."""
    usage: Usage
