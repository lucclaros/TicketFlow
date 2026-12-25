"""The adapters over Anthropic's and OpenAI's SDKs (P1.5), against mocked transports only."""

import json
import logging
import os
from decimal import Decimal
from typing import Any

import httpx2
import pytest
from fastapi.testclient import TestClient

from ticketflow_ai.app import create_app
from ticketflow_ai.llm import (
    ChatResult,
    EmbeddingResult,
    Message,
    ModelError,
    ModelInputTooLongError,
    ModelOutputError,
    ModelRejectedError,
    Models,
    ModelTimeoutError,
    ModelUnavailableError,
    Prices,
    ToolCall,
    ToolSpec,
)
from ticketflow_ai.llm.calls import RetryPolicy
from ticketflow_ai.logs import JsonFormatter
from ticketflow_ai.services import Overrides

from .fake_api import FakeApi
from .fake_paid import (
    ANTHROPIC_KEY,
    CLAUDE,
    EMBEDDING,
    GPT,
    OPENAI_KEY,
    FakePaid,
    claude,
    embeddings,
    gpt,
    message_item,
    output_text,
    paid_values,
    text_block,
    with_models,
)
from .stub_retriever import StubRetriever
from .support import make_settings
from .test_runs import HEADERS, names
from .test_triage import TRIAGE

TOOL = ToolSpec(
    "get_ticket_details",
    "Reads a ticket.",
    {
        "type": "object",
        "properties": {"number": {"type": "integer"}, "why": {"type": "string"}},
        "required": ["number"],
        "additionalProperties": False,
    },
)
SCHEMA: dict[str, Any] = {
    "type": "object",
    "properties": {
        "answer": {"type": "string", "maxLength": 500},
        "citations": {"type": "array", "items": {"type": "integer", "enum": [1, 2]}},
    },
    "required": ["answer", "citations"],
    "additionalProperties": False,
}
ASK = [Message("system", "Be brief."), Message("user", "Show ticket 7.")]
THINKING = {"type": "thinking", "thinking": "", "signature": "opaque-signature"}
REASONING = {"type": "reasoning", "id": "rs_1", "summary": [], "encrypted_content": "opaque"}
PROVIDERS = ["anthropic", "openai"]


@pytest.fixture(autouse=True)
def _no_waits(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(RetryPolicy, "delay", lambda self, retry, jitter: 0.0)


def chat(
    fake: FakePaid, messages: list[Message] | None = None, *, provider: str, **options: Any
) -> ChatResult:
    async def work(models: Models) -> ChatResult:
        return await models.chat.chat(messages or ASK, purpose="test", **options)

    return with_models(fake, work, provider=provider)


def failure(fake: FakePaid, *, provider: str, **options: Any) -> ModelError:
    with pytest.raises(ModelError) as raised:
        chat(fake, provider=provider, **options)
    return raised.value


def answered(provider: str, text: str) -> httpx2.Response:
    if provider == "anthropic":
        return claude(THINKING, text_block(text))
    return gpt(REASONING, message_item(output_text(text)))


def asked_for_tools(provider: str) -> httpx2.Response:
    if provider == "anthropic":
        return claude(
            THINKING,
            text_block("Reading both."),
            {"type": "tool_use", "id": "c1", "name": "get_ticket_details", "input": {"number": 7}},
            {"type": "tool_use", "id": "c2", "name": "get_ticket_details", "input": {"number": 8}},
            stop="tool_use",
        )
    return gpt(
        REASONING,
        message_item(output_text("Reading both.")),
        *(
            {
                "type": "function_call",
                "id": f"fc_{number}",
                "call_id": call,
                "name": "get_ticket_details",
                "arguments": json.dumps({"number": number}),
                "status": "completed",
            }
            for call, number in (("c1", 7), ("c2", 8))
        ),
    )


def test_what_anthropic_is_sent() -> None:
    fake = FakePaid(answered("anthropic", "{}"))

    chat(fake, provider="anthropic", tools=[TOOL], output_schema=SCHEMA)

    [request], [body] = fake.requests, fake.bodies
    assert str(request.url) == "https://api.anthropic.com/v1/messages"
    # The version of the API whose shapes the adapter was written for.
    assert request.headers["anthropic-version"] == "2026-10-21"
    assert ANTHROPIC_KEY in {
        request.headers.get("x-api-key"),
        request.headers.get("authorization", "").removeprefix("Bearer "),
    }
    # The whole request: no sampling parameters, which current models refuse.
    output = body.pop("output_config")
    assert body == {
        "model": CLAUDE,
        "max_tokens": 16_000,
        "system": "Be brief.",
        "messages": [{"role": "user", "content": "Show ticket 7."}],
        "tools": [
            {
                "name": "get_ticket_details",
                "description": "Reads a ticket.",
                "input_schema": TOOL.parameters,
            }
        ],
    }
    assert output["effort"] == "medium"
    assert output["format"]["type"] == "json_schema"
    schema = output["format"]["schema"]
    assert schema["required"] == ["answer", "citations"]
    assert schema["additionalProperties"] is False
    assert schema["properties"]["citations"]["items"]["enum"] == [1, 2]
    # The API refuses maxLength: the description says it instead.
    assert "maxLength" not in schema["properties"]["answer"]
    assert "500" in schema["properties"]["answer"]["description"]
    # The caller's schema is as it was.
    assert SCHEMA["properties"]["answer"] == {"type": "string", "maxLength": 500}


def test_what_openai_is_sent() -> None:
    fake = FakePaid(answered("openai", "{}"))

    chat(fake, provider="openai", tools=[TOOL], output_schema=SCHEMA)

    [request], [body] = fake.requests, fake.bodies
    assert str(request.url) == "https://api.openai.com/v1/responses"
    assert request.headers["authorization"] == f"Bearer {OPENAI_KEY}"
    assert body == {
        "model": GPT,
        "input": [
            {"role": "system", "content": "Be brief."},
            {"role": "user", "content": "Show ticket 7."},
        ],
        "max_output_tokens": 25_000,
        "reasoning": {"effort": "medium"},
        # OpenAI is asked to keep nothing.
        "store": False,
        "tools": [
            {
                "type": "function",
                "name": "get_ticket_details",
                "description": "Reads a ticket.",
                "parameters": TOOL.parameters,
                "strict": False,
            }
        ],
        "text": {
            "format": {"type": "json_schema", "name": "answer", "schema": SCHEMA, "strict": True}
        },
    }


@pytest.mark.parametrize("provider", PROVIDERS)
def test_the_answer_and_its_usage_are_read(provider: str) -> None:
    result = chat(FakePaid(answered(provider, "Ticket 7 is open.")), provider=provider)

    assert (result.content, result.tool_calls) == ("Ticket 7 is open.", ())
    usage = result.usage
    assert (usage.provider, usage.purpose, usage.attempts) == (provider, "test", 1)
    assert usage.model == (CLAUDE if provider == "anthropic" else GPT)
    assert (usage.input_tokens, usage.output_tokens, usage.error) == (1000, 100, None)
    # 1000 at 4 dollars per million, and 100 at 20.
    assert usage.cost == Decimal("0.006")


def test_tokens_of_the_cache_have_their_own_prices() -> None:
    # Anthropic's input_tokens leaves the cache out, and OpenAI's includes it.
    anthropic = chat(
        FakePaid(
            claude(
                text_block("Hi"),
                input_tokens=100,
                cache_read_input_tokens=700,
                cache_creation_input_tokens=200,
            )
        ),
        provider="anthropic",
    )
    openai = chat(
        FakePaid(gpt(message_item(output_text("Hi")), cached=700, written=200)), provider="openai"
    )

    # 100 * 4 + 700 * 0.2 + 200 * 5 + 100 * 20, per million.
    for result in (anthropic, openai):
        assert result.usage.input_tokens == 1000
        assert result.usage.cost == Decimal("0.00354")


def test_without_prices_for_the_cache_its_tokens_cost_as_the_rest() -> None:
    prices = Prices(Decimal(4), Decimal(20))

    assert prices.cost(input=100, output=0, cached=700, written=200) == Decimal("0.004")


@pytest.mark.parametrize("provider", PROVIDERS)
def test_a_conversation_with_tools_goes_back_as_the_provider_sent_it(provider: str) -> None:
    fake = FakePaid(asked_for_tools(provider), answered(provider, "Done."))
    first = chat(fake, provider=provider, tools=[TOOL])
    assert first.tool_calls == (
        ToolCall("get_ticket_details", {"number": 7}, "c1"),
        ToolCall("get_ticket_details", {"number": 8}, "c2"),
    )
    assert first.content == "Reading both."

    turns = [
        *ASK,
        Message("assistant", first.content, first.tool_calls, replay=first.replay),
        Message("tool", "seven", tool_name="get_ticket_details", tool_call_id="c1"),
        Message("tool", "eight", tool_name="get_ticket_details", tool_call_id="c2"),
    ]
    chat(fake, turns, provider=provider, tools=[TOOL])

    sent = json.loads(asked_for_tools(provider).content)
    if provider == "anthropic":
        assert fake.bodies[1]["messages"][1:] == [
            {"role": "assistant", "content": sent["content"]},
            {
                "role": "user",
                "content": [
                    {"type": "tool_result", "tool_use_id": "c1", "content": "seven"},
                    {"type": "tool_result", "tool_use_id": "c2", "content": "eight"},
                ],
            },
        ]
    else:
        assert fake.bodies[1]["input"][2:] == [
            *sent["output"],
            {"type": "function_call_output", "call_id": "c1", "output": "seven"},
            {"type": "function_call_output", "call_id": "c2", "output": "eight"},
        ]


@pytest.mark.parametrize("provider", PROVIDERS)
def test_an_edited_conversation_goes_back_without_the_reasoning(provider: str) -> None:
    fake = FakePaid(answered(provider, "Done."))
    turns = [
        *ASK,
        Message("assistant", "", (ToolCall("get_ticket_details", {"number": 7}, "c1"),)),
        Message("tool", "seven", tool_name="get_ticket_details", tool_call_id="c1"),
        Message("assistant", ""),
        Message("user", "Go on."),
    ]

    chat(fake, turns, provider=provider, tools=[TOOL])

    [body] = fake.bodies
    if provider == "anthropic":
        use = {
            "type": "tool_use",
            "id": "c1",
            "name": "get_ticket_details",
            "input": {"number": 7},
        }
        # Without the empty answer: the API refuses one.
        assert [turn["content"] for turn in body["messages"][1:]] == [
            [use],
            [{"type": "tool_result", "tool_use_id": "c1", "content": "seven"}],
            "Go on.",
        ]
    else:
        assert body["input"][2] == {
            "type": "function_call",
            "call_id": "c1",
            "name": "get_ticket_details",
            "arguments": '{"number": 7}',
        }


HALF_CALL = {"type": "tool_use", "id": "c1", "name": "get_ticket_details", "input": {}}


@pytest.mark.parametrize(
    ("provider", "answer", "error"),
    [
        ("anthropic", claude(stop="refusal"), ModelRejectedError),
        ("anthropic", claude(HALF_CALL, stop="max_tokens"), ModelOutputError),
        ("anthropic", claude(HALF_CALL, stop="schema_enforcement_failed"), ModelOutputError),
        ("anthropic", claude(stop="model_context_window_exceeded"), ModelInputTooLongError),
        ("anthropic", claude(stop="pause_turn"), ModelOutputError),
        ("anthropic", claude(HALF_CALL | {"input": [1]}, stop="tool_use"), ModelOutputError),
        (
            "openai",
            gpt(message_item({"type": "refusal", "refusal": "No, Rita."})),
            ModelRejectedError,
        ),
        ("openai", gpt(status="incomplete", reason="max_output_tokens"), ModelOutputError),
        ("openai", gpt(status="incomplete", reason="content_filter"), ModelRejectedError),
        ("openai", gpt(status="incomplete"), ModelOutputError),
        ("openai", gpt(status="failed"), ModelUnavailableError),
        (
            "openai",
            gpt({"type": "function_call", "call_id": "c1", "name": "x", "arguments": "{"}),
            ModelOutputError,
        ),
    ],
)
def test_an_answer_that_cannot_be_used_is_an_error_with_what_it_cost(
    provider: str, answer: httpx2.Response, error: type[ModelError]
) -> None:
    raised = failure(FakePaid(answer), provider=provider)

    assert type(raised) is error
    assert "Rita" not in str(raised)
    usage = raised.failed_usage("test", 12.5)
    assert (usage.input_tokens, usage.output_tokens, usage.cost) == (1000, 100, Decimal("0.006"))
    assert (usage.error, usage.latency_ms, usage.attempts) == (error.code, 12.5, 1)


@pytest.mark.parametrize("provider", PROVIDERS)
@pytest.mark.parametrize("status", [429, 500, 529])
def test_a_busy_provider_is_retried_by_the_projects_policy_alone(
    provider: str, status: int
) -> None:
    busy = httpx2.Response(status, json={"error": {"type": "x", "message": "Busy, Rita."}})

    result = chat(FakePaid(busy, busy, answered(provider, "Hi")), provider=provider)
    assert result.usage.attempts == 3

    fake = FakePaid(busy, busy, busy)
    raised = failure(fake, provider=provider)
    assert type(raised) is ModelUnavailableError
    assert (raised.attempts, len(fake.requests)) == (3, 3)
    assert raised.reason == f"answered {status} 3 times"


@pytest.mark.parametrize("provider", PROVIDERS)
@pytest.mark.parametrize(
    ("step", "error", "requests"),
    [
        (httpx2.ReadTimeout("slow"), ModelTimeoutError, 3),
        (httpx2.ConnectError("down"), ModelUnavailableError, 1),
        (httpx2.Response(400, json={"error": {"message": "Rita"}}), ModelRejectedError, 1),
        (httpx2.Response(401, json={"error": {"message": "Rita"}}), ModelRejectedError, 1),
        (httpx2.Response(413, json={"error": {"message": "Rita"}}), ModelInputTooLongError, 1),
        (
            httpx2.Response(302, headers={"location": "https://elsewhere.test"}),
            ModelRejectedError,
            1,
        ),
        (httpx2.Response(200, text="<html>Rita</html>"), ModelOutputError, 1),
        (
            httpx2.Response(200, text="{", headers={"content-type": "application/json"}),
            ModelOutputError,
            1,
        ),
    ],
    ids=["timeout", "down", "400", "401", "413", "redirect", "not JSON", "broken JSON"],
)
def test_the_sdks_errors_become_the_projects(
    provider: str, step: httpx2.Response | Exception, error: type[ModelError], requests: int
) -> None:
    fake = FakePaid(*[step] * requests)

    raised = failure(fake, provider=provider)

    assert type(raised) is error
    assert (raised.attempts, len(fake.requests)) == (requests, requests)
    assert "Rita" not in str(raised)
    assert raised.failed_usage("test", 1.0).cost == 0


def test_openais_code_says_that_the_text_was_too_long() -> None:
    body = {"error": {"code": "context_length_exceeded", "message": "x", "type": "y"}}

    raised = failure(FakePaid(httpx2.Response(400, json=body)), provider="openai")

    assert type(raised) is ModelInputTooLongError


@pytest.mark.parametrize("provider", PROVIDERS)
def test_the_environment_sends_no_request_elsewhere(
    provider: str, monkeypatch: pytest.MonkeyPatch
) -> None:
    for name in ("ANTHROPIC_BASE_URL", "OPENAI_BASE_URL", "HTTPS_PROXY"):
        monkeypatch.setenv(name, "https://elsewhere.test")
    for name in (
        "ANTHROPIC_API_KEY",
        "ANTHROPIC_AUTH_TOKEN",
        "OPENAI_API_KEY",
        "OPENAI_ORG_ID",
        "OPENAI_PROJECT_ID",
    ):
        monkeypatch.setenv(name, "another-value")
    for name in ("ANTHROPIC_CUSTOM_HEADERS", "OPENAI_CUSTOM_HEADERS"):
        monkeypatch.setenv(name, "X-Chosen-By: another-value")
    fake = FakePaid(answered(provider, "Hi"))

    chat(fake, provider=provider)

    [request] = fake.requests
    assert request.url.host == f"api.{provider}.com"
    assert "another-value" not in str(request.headers.multi_items())
    # They are hidden from the SDK only.
    assert os.environ["OPENAI_ORG_ID"] == "another-value"


@pytest.mark.parametrize("provider", PROVIDERS)
def test_no_log_line_holds_the_key_or_the_conversation(
    provider: str, caplog: pytest.LogCaptureFixture
) -> None:
    busy = httpx2.Response(500, json={"error": {"message": "About Rita"}})
    fake = FakePaid(busy, answered(provider, "Rita's laptop"))

    with caplog.at_level(logging.DEBUG):
        chat(fake, [Message("user", "Ticket about Rita's laptop")], provider=provider)

    lines = "\n".join(JsonFormatter().format(record) for record in caplog.records)
    assert "Model call retried" in lines
    assert '"cost": "0.006' in lines
    for text in ("Rita", ANTHROPIC_KEY, OPENAI_KEY):
        assert text not in lines


def embed(fake: FakePaid, *texts: str) -> EmbeddingResult:
    async def work(models: Models) -> EmbeddingResult:
        return await models.embedder.embed_documents(texts, purpose="test")

    return with_models(fake, work)


def test_openais_vectors_have_the_size_the_service_stores() -> None:
    # Out of order: the index says whose each one is.
    fake = FakePaid(embeddings([(1, [0.5] * 768), (0, [0.25] * 768)]))

    result = embed(fake, "one", "two")

    assert [vector[0] for vector in result.vectors] == [0.25, 0.5]
    assert result.usage.input_tokens == 50
    assert result.usage.cost == Decimal("0.000001")
    assert str(fake.requests[0].url) == "https://api.openai.com/v1/embeddings"
    assert fake.bodies == [
        {
            "model": EMBEDDING,
            "input": ["one", "two"],
            "dimensions": 768,
            "encoding_format": "float",
        }
    ]


@pytest.mark.parametrize(
    "vectors",
    [[(0, [0.5] * 1536)], [], [(0, [0.5] * 768), (1, [0.5] * 768)], [(1, [0.5] * 768)]],
    ids=["size", "none", "too many", "index"],
)
def test_vectors_of_the_wrong_shape_are_an_output_error(
    vectors: list[tuple[int, list[float]]],
) -> None:
    with pytest.raises(ModelOutputError) as raised:
        embed(FakePaid(embeddings(vectors)), "one")

    assert raised.value.failed_usage("test", 1.0).input_tokens == 50


def test_no_texts_means_no_request() -> None:
    fake = FakePaid()

    assert embed(fake).vectors == ()
    assert fake.requests == []


@pytest.mark.parametrize("provider", PROVIDERS)
def test_a_triage_run_with_a_paid_model_reports_every_call(provider: str) -> None:
    busy = httpx2.Response(529, json={"error": {"message": "Busy"}})
    if provider == "anthropic":
        cut = claude(HALF_CALL, stop="max_tokens")
    else:
        cut = gpt(status="incomplete", reason="max_output_tokens")
    fake = FakePaid(cut, busy, asked_for_tools(provider), busy, busy, busy)
    settings = make_settings(**paid_values(provider))
    overrides = Overrides(
        retriever=StubRetriever([]),
        api_transport=FakeApi().transport(),
        paid_transport=fake.transport(),
    )

    with TestClient(create_app(settings, overrides)) as client:
        response = client.post("/v1/runs", json=TRIAGE, headers=HEADERS)

    answer = response.json()
    assert (answer["status"], answer["errorCode"]) == ("failed", "model_unavailable")
    assert names(answer).count("choose_action") == 3
    calls = [
        (call["error"], call["attempts"], call["inputTokens"], call["cost"])
        for call in answer["llmCalls"]
    ]
    assert calls == [
        # It was paid for, and its half call did not run.
        ("model_output_invalid", 1, 1000, 0.006),
        (None, 2, 1000, 0.006),
        ("model_unavailable", 3, 0, 0),
    ]
    # Both results went back with the IDs of their calls.
    last = json.dumps(fake.bodies[-1])
    assert last.count('"c1"') == last.count('"c2"') == 2
    assert "opaque" in last


@pytest.mark.parametrize("provider", PROVIDERS)
def test_a_shortened_conversation_leaves_the_reasoning_out(provider: str) -> None:
    if provider == "anthropic":
        full = claude(stop="model_context_window_exceeded")
    else:
        full = httpx2.Response(400, json={"error": {"code": "context_length_exceeded"}})
    fake = FakePaid(asked_for_tools(provider), full, answered(provider, "Nothing to do."))
    # The agent asks once more when a run proposes nothing.
    fake.steps.append(answered(provider, "Nothing to do."))
    overrides = Overrides(
        retriever=StubRetriever([]),
        api_transport=FakeApi().transport(),
        paid_transport=fake.transport(),
    )

    with TestClient(create_app(make_settings(**paid_values(provider)), overrides)) as client:
        answer = client.post("/v1/runs", json=TRIAGE, headers=HEADERS).json()

    assert answer["status"] == "succeeded"
    # What a provider sent is only valid after the very conversation it answered.
    assert ["opaque" in json.dumps(body) for body in fake.bodies] == [False, True, False, False]
    assert '"c1"' in json.dumps(fake.bodies[2])
