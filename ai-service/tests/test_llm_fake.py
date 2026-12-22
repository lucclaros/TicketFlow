import asyncio
import json
import math

import pytest

from ticketflow_ai.llm.errors import ModelTimeoutError
from ticketflow_ai.llm.fake import (
    DEFAULT_REPLY,
    FakeChatModel,
    HashingEmbedder,
    ReceivedCall,
    Reply,
)
from ticketflow_ai.llm.types import ChatResult, Message, ToolCall, ToolSpec

TOOL = ToolSpec("search_tickets", "Search tickets.", {"type": "object"})


def ask(model: FakeChatModel, text: str, *, tools: tuple[ToolSpec, ...] = ()) -> ChatResult:
    return asyncio.run(model.chat([Message("user", text)], purpose="test", tools=tools))


def dot(a: tuple[float, ...], b: tuple[float, ...]) -> float:
    return sum(x * y for x, y in zip(a, b, strict=True))


def test_the_fake_answers_from_its_script_in_order() -> None:
    call = ToolCall("search_tickets", {"query": "vpn"})
    model = FakeChatModel(
        [
            Reply("First."),
            Reply(tool_calls=(call,)),
            lambda received: Reply(f"Saw {len(received.messages)} message."),
        ]
    )

    first = ask(model, "One")
    second = ask(model, "Two", tools=(TOOL,))
    third = ask(model, "Three")

    assert (first.content, first.tool_calls) == ("First.", ())
    assert (second.content, second.tool_calls) == ("", (call,))
    assert third.content == "Saw 1 message."


def test_the_fake_records_every_call() -> None:
    model = FakeChatModel()
    schema = {"type": "object"}

    asyncio.run(
        model.chat([Message("user", "Hi")], purpose="analysis", tools=[TOOL], output_schema=schema)
    )

    assert model.calls == [ReceivedCall((Message("user", "Hi"),), (TOOL,), schema, "analysis")]


def test_a_scripted_error_is_raised() -> None:
    model = FakeChatModel([ModelTimeoutError("timed out", provider="fake", model="fake-chat")])

    with pytest.raises(ModelTimeoutError):
        ask(model, "Hi")


def test_a_script_that_runs_out_fails_the_test() -> None:
    model = FakeChatModel([Reply("Only one.")])
    ask(model, "One")

    with pytest.raises(RuntimeError, match="no step left"):
        ask(model, "Two")


def test_without_a_script_every_call_gets_the_default_reply() -> None:
    model = FakeChatModel()

    assert [ask(model, text).content for text in ("a", "b")] == [DEFAULT_REPLY, DEFAULT_REPLY]


def test_the_fake_counts_words_as_tokens() -> None:
    model = FakeChatModel([Reply("Done, reset.")])

    usage = ask(model, "Reset my password now").usage

    assert (usage.provider, usage.model, usage.purpose) == ("fake", "fake-chat", "test")
    assert (usage.input_tokens, usage.output_tokens, usage.attempts) == (4, 2, 1)


def test_hashing_vectors_are_deterministic_and_normalized() -> None:
    vector = HashingEmbedder().vector("Reset a forgotten password")

    assert len(vector) == 768
    assert vector == HashingEmbedder().vector("reset A forgotten PASSWORD!")
    assert math.isclose(dot(vector, vector), 1.0)


def test_hashing_vectors_do_not_change_across_versions() -> None:
    # Stored vectors stay comparable only if the hashing never changes.
    vector = HashingEmbedder(8).vector("password")

    assert [index for index, value in enumerate(vector) if value] == [5]
    assert vector[5] == 1.0


def test_texts_that_share_words_are_closer() -> None:
    embedder = HashingEmbedder()
    query = embedder.vector("forgotten password")

    near = embedder.vector("How to reset a forgotten password")
    far = embedder.vector("The printer shows error E-104")

    assert dot(query, near) > dot(query, far)


def test_a_text_without_words_is_the_zero_vector() -> None:
    assert HashingEmbedder(4).vector("!!! ---") == (0.0, 0.0, 0.0, 0.0)


def test_the_embedder_returns_one_vector_per_text() -> None:
    embedder = HashingEmbedder()

    result = asyncio.run(embedder.embed_documents(["reset password", "printer"], purpose="test"))
    query = asyncio.run(embedder.embed_query("password", purpose="test"))

    assert result.vectors == (embedder.vector("reset password"), embedder.vector("printer"))
    assert query.vectors == (embedder.vector("password"),)
    assert (result.usage.input_tokens, result.usage.provider) == (3, "fake")
    assert embedder.dimensions == 768


def test_the_dimensions_must_be_positive() -> None:
    with pytest.raises(ValueError, match="positive"):
        HashingEmbedder(0)


def test_without_a_script_a_schema_gets_the_simplest_json_that_follows_it() -> None:
    schema = {
        "type": "object",
        "properties": {
            "summary": {"type": "string", "maxLength": 10},
            "tags": {"type": "array", "items": {"type": "string"}, "minItems": 1},
            "kind": {"enum": ["question", "incident"]},
            "count": {"type": "integer", "minimum": 2},
            "urgent": {"type": "boolean"},
            "note": {"type": "string"},
        },
        "required": ["summary", "tags", "kind", "count", "urgent"],
    }

    result = asyncio.run(
        FakeChatModel().chat([Message("user", "Hi")], purpose="test", output_schema=schema)
    )

    assert json.loads(result.content) == {
        "summary": DEFAULT_REPLY[:10],
        "tags": [DEFAULT_REPLY],
        "kind": "question",
        "count": 2,
        "urgent": False,
    }
