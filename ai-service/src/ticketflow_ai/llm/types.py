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
    id: str = ""
    """What the provider calls it. Its result goes back with the same ID. Ollama gives none."""


@dataclass(frozen=True, slots=True)
class Message:
    role: Role
    content: str
    tool_calls: tuple[ToolCall, ...] = ()
    """Assistant messages only: the calls the model asked for."""
    tool_name: str | None = None
    """Tool messages only: the tool whose result this is."""
    tool_call_id: str = ""
    """Tool messages only: the ID of the call whose result this is."""
    replay: tuple[JsonObject, ...] = ()
    """Assistant messages only: the answer's own `ChatResult.replay`."""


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
    error: str | None = None
    """The code of the error of a call that failed. Its tokens are 0 unless the provider reported
    them."""


@dataclass(frozen=True, slots=True)
class Prices:
    """US dollars per million tokens. A provider's cache has its own prices: without them, those
    tokens cost as much as the rest of the input."""

    input: Decimal
    output: Decimal = Decimal(0)
    cached_input: Decimal | None = None
    cache_write: Decimal | None = None

    def cost(self, *, input: int, output: int, cached: int = 0, written: int = 0) -> Decimal:
        """`input` leaves out the tokens read from the cache and written to it."""
        cached_price = self.input if self.cached_input is None else self.cached_input
        write_price = self.input if self.cache_write is None else self.cache_write
        return (
            input * self.input
            + output * self.output
            + cached * cached_price
            + written * write_price
        ) / 1_000_000


@dataclass(frozen=True, slots=True)
class ChatResult:
    content: str
    tool_calls: tuple[ToolCall, ...]
    usage: Usage
    replay: tuple[JsonObject, ...] = ()
    """The answer as the provider sent it, reasoning included, for the next call of the same
    conversation. Only its own adapter reads it. It is valid only while everything before it stays
    as it was: whoever edits the conversation leaves it out."""


@dataclass(frozen=True, slots=True)
class EmbeddingResult:
    vectors: tuple[tuple[float, ...], ...]
    """One vector per text, in the order of the texts."""
    usage: Usage
