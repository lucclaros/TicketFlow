import io
import logging
from typing import Any

import httpx2
import pytest

from ticketflow_ai.llm.calls import JsonClient
from ticketflow_ai.llm.errors import (
    ModelError,
    ModelInputTooLongError,
    ModelOutputError,
    ModelRejectedError,
)
from ticketflow_ai.llm.ollama import OllamaChatModel, OllamaEmbedder, unload
from ticketflow_ai.llm.types import ChatResult, EmbeddingResult, Message, ToolCall, ToolSpec
from ticketflow_ai.logs import JsonFormatter

from .fake_ollama import FakeOllama, Route, chat_route, embed_route, run_with

TOOL = ToolSpec(
    "get_ticket_details",
    "Get a ticket.",
    {"type": "object", "properties": {"ticket_id": {"type": "string"}}, "required": ["ticket_id"]},
)


def chat(fake: FakeOllama, messages: list[Message], **options: Any) -> ChatResult:
    async def work(calls: JsonClient) -> ChatResult:
        model = OllamaChatModel(calls, model="qwen3:1.7b", keep_alive_seconds=120)
        return await model.chat(messages, purpose="test", **options)

    return run_with(fake, work)


def test_a_chat_request_carries_the_conversation_the_tools_and_keep_alive() -> None:
    fake = FakeOllama({"/api/chat": chat_route({"role": "assistant", "content": "Done."})})
    messages = [
        Message("system", "Be brief."),
        Message("user", "Show ticket 7."),
        Message("assistant", "", tool_calls=(ToolCall("get_ticket_details", {"ticket_id": "7"}),)),
        Message("tool", '{"title": "Printer"}', tool_name="get_ticket_details"),
    ]

    result = chat(fake, messages, tools=[TOOL])

    [body] = fake.bodies("/api/chat")
    assert body == {
        "model": "qwen3:1.7b",
        "messages": [
            {"role": "system", "content": "Be brief."},
            {"role": "user", "content": "Show ticket 7."},
            {
                "role": "assistant",
                "content": "",
                "tool_calls": [
                    {"function": {"name": "get_ticket_details", "arguments": {"ticket_id": "7"}}}
                ],
            },
            {"role": "tool", "content": '{"title": "Printer"}', "tool_name": "get_ticket_details"},
        ],
        "stream": False,
        "keep_alive": "120s",
        "think": False,
        "options": {"temperature": 0.0},
        "truncate": False,
        "shift": False,
        "tools": [
            {
                "type": "function",
                "function": {
                    "name": "get_ticket_details",
                    "description": "Get a ticket.",
                    "parameters": TOOL.parameters,
                },
            }
        ],
    }
    assert (result.content, result.tool_calls) == ("Done.", ())


def test_think_is_sent_as_set() -> None:
    fake = FakeOllama({"/api/chat": chat_route({"role": "assistant", "content": "Done."})})

    async def work(calls: JsonClient) -> ChatResult:
        model = OllamaChatModel(calls, model="qwen3:1.7b", keep_alive_seconds=120, think=True)
        return await model.chat([Message("user", "Hi")], purpose="test")

    run_with(fake, work)

    assert fake.bodies("/api/chat")[0]["think"] is True


@pytest.mark.parametrize(
    ("status", "message", "error"),
    [
        (
            400,
            "request (6388 tokens) exceeds the available context size (4096 tokens)",
            ModelInputTooLongError,
        ),
        (
            400,
            "the prompt is longer than the context length currently available to the model",
            ModelInputTooLongError,
        ),
        (400, "the input length exceeds the context length", ModelInputTooLongError),
        (400, "invalid format", ModelRejectedError),
        (404, "exceeds the context", ModelRejectedError),
    ],
)
def test_a_text_longer_than_the_context_has_its_own_error(
    status: int, message: str, error: type[ModelError]
) -> None:
    fake = FakeOllama({"/api/chat": lambda body: httpx2.Response(status, json={"error": message})})

    with pytest.raises(ModelRejectedError) as raised:
        chat(fake, [Message("user", "Hi")])

    assert type(raised.value) is error
    # Neither retried nor quoted.
    assert len(fake.sent) == 1
    assert message not in str(raised.value)


def test_an_answer_that_fills_the_context_is_an_error_and_not_a_cut_answer() -> None:
    def route(body: dict[str, Any]) -> httpx2.Response:
        message = {"role": "assistant", "content": '{"answer": "Half'}
        return httpx2.Response(200, json={"message": message, "done_reason": "length"})

    with pytest.raises(ModelInputTooLongError):
        chat(FakeOllama({"/api/chat": route}), [Message("user", "Hi")])


def test_the_usage_comes_from_ollamas_counts() -> None:
    fake = FakeOllama({"/api/chat": chat_route({"role": "assistant", "content": "Done."})})

    usage = chat(fake, [Message("user", "Hi")]).usage

    assert (usage.provider, usage.model, usage.purpose) == ("ollama", "qwen3:1.7b", "test")
    assert (usage.input_tokens, usage.output_tokens, usage.attempts) == (21, 7, 1)
    assert usage.cost == 0


def test_an_output_schema_is_sent_as_the_format() -> None:
    fake = FakeOllama({"/api/chat": chat_route({"role": "assistant", "content": "{}"})})
    schema = {"type": "object", "properties": {"action": {"enum": ["a", "b"]}}}

    chat(fake, [Message("user", "Next?")], output_schema=schema)

    [body] = fake.bodies("/api/chat")
    assert body["format"] == schema
    assert "tools" not in body


@pytest.mark.parametrize(
    "arguments", [{"ticket_id": "7"}, '{"ticket_id": "7"}'], ids=["object", "JSON string"]
)
def test_tool_calls_are_read(arguments: object) -> None:
    message = {
        "role": "assistant",
        "content": "",
        "tool_calls": [{"function": {"name": "get_ticket_details", "arguments": arguments}}],
    }
    fake = FakeOllama({"/api/chat": chat_route(message)})

    result = chat(fake, [Message("user", "Show ticket 7.")], tools=[TOOL])

    assert result.tool_calls == (ToolCall("get_ticket_details", {"ticket_id": "7"}),)


def _calls(*calls: object) -> dict[str, object]:
    return {"role": "assistant", "content": "", "tool_calls": list(calls)}


@pytest.mark.parametrize(
    "message",
    [
        None,
        {"role": "assistant", "content": 3},
        {"role": "assistant", "content": "", "tool_calls": "get_ticket_details"},
        _calls({"function": {"arguments": {}}}),
        _calls({"function": {"name": "", "arguments": {}}}),
        _calls({"function": {"name": "x", "arguments": "not json"}}),
        _calls({"function": {"name": "x", "arguments": [1]}}),
        _calls("x"),
    ],
    ids=[
        "no message",
        "content not text",
        "calls not a list",
        "no name",
        "empty name",
        "arguments not JSON",
        "arguments not an object",
        "call not an object",
    ],
)
def test_a_malformed_answer_is_an_output_error(message: dict[str, Any] | None) -> None:
    fake = FakeOllama({"/api/chat": chat_route(message)})

    with pytest.raises(ModelOutputError):
        chat(fake, [Message("user", "Hi")], tools=[TOOL])


def test_the_usage_line_holds_no_text_of_the_conversation(caplog: pytest.LogCaptureFixture) -> None:
    answer = {"role": "assistant", "content": "The answer mentions Rita's laptop."}
    fake = FakeOllama({"/api/chat": chat_route(answer)})

    with caplog.at_level(logging.INFO, logger="ticketflow_ai.llm"):
        chat(fake, [Message("user", "Ticket about Rita's laptop")])

    formatted = io.StringIO()
    formatter = JsonFormatter()
    for record in caplog.records:
        formatted.write(formatter.format(record) + "\n")
    assert "Model call" in formatted.getvalue()
    assert "Rita" not in formatted.getvalue()
    assert "laptop" not in formatted.getvalue()


def embed(
    fake: FakeOllama, documents: list[str], query: str | None = None, *, model: str
) -> list[EmbeddingResult]:
    async def work(calls: JsonClient) -> list[EmbeddingResult]:
        embedder = OllamaEmbedder(calls, model=model, dimensions=768, keep_alive_seconds=60)
        results = [await embedder.embed_documents(documents, purpose="test")]
        if query is not None:
            results.append(await embedder.embed_query(query, purpose="test"))
        return results

    return run_with(fake, work)


@pytest.mark.parametrize("model", ["nomic-embed-text", "nomic-embed-text:latest"])
def test_nomic_embed_text_gets_its_task_prefixes(model: str) -> None:
    fake = FakeOllama({"/api/embed": embed_route()})

    documents, query = embed(fake, ["Reset a password."], "password", model=model)

    assert fake.bodies("/api/embed") == [
        {
            "model": model,
            "input": ["search_document: Reset a password."],
            "keep_alive": "60s",
            "truncate": False,
        },
        {
            "model": model,
            "input": ["search_query: password"],
            "keep_alive": "60s",
            "truncate": False,
        },
    ]
    assert [len(vector) for vector in documents.vectors] == [768]
    assert (documents.usage.input_tokens, query.usage.input_tokens) == (9, 9)


def test_other_embedding_models_get_no_prefix() -> None:
    fake = FakeOllama({"/api/embed": embed_route()})

    embed(fake, ["Reset a password."], "password", model="another-embedder")

    assert [body["input"] for body in fake.bodies("/api/embed")] == [
        ["Reset a password."],
        ["password"],
    ]


@pytest.mark.parametrize(
    "route",
    [
        embed_route(dimensions=384),
        embed_route(count=2),
        lambda body: httpx2.Response(200, json={"embeddings": [["a"] * 768]}),
        lambda body: httpx2.Response(200, json={"embeddings": [[True] * 768]}),
        lambda body: httpx2.Response(200, json={}),
    ],
    ids=["wrong size", "wrong count", "not numbers", "booleans", "no vectors"],
)
def test_vectors_of_the_wrong_shape_are_an_output_error(route: Route) -> None:
    fake = FakeOllama({"/api/embed": route})

    with pytest.raises(ModelOutputError):
        embed(fake, ["Reset a password."], model="nomic-embed-text")


def test_no_texts_means_no_request() -> None:
    fake = FakeOllama()

    [result] = embed(fake, [], model="nomic-embed-text")

    assert result.vectors == ()
    assert fake.sent == []


def test_unload_asks_for_a_keep_alive_of_zero() -> None:
    answer = {"model": "qwen3:1.7b", "done": True, "done_reason": "unload"}
    fake = FakeOllama({"/api/generate": lambda body: httpx2.Response(200, json=answer)})

    run_with(fake, lambda calls: unload(calls, "qwen3:1.7b"))

    assert fake.bodies("/api/generate") == [{"model": "qwen3:1.7b", "keep_alive": 0}]
