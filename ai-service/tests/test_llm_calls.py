import asyncio
import logging

import httpx2
import pytest

from ticketflow_ai.llm.calls import JsonAnswer, JsonClient, RetryPolicy, log_usage
from ticketflow_ai.llm.errors import (
    ModelOutputError,
    ModelRejectedError,
    ModelTimeoutError,
    ModelUnavailableError,
)
from ticketflow_ai.llm.types import Usage

from .fake_ollama import BASE_URL

REQUEST_SECONDS = 0.25
"""How long each request takes on the fake clock."""


class Scripted:
    """A JsonClient whose transport answers from a list of steps, with a fake clock and sleep."""

    def __init__(
        self,
        *steps: httpx2.Response | Exception,
        policy: RetryPolicy | None = None,
        jitter: float = 1.0,
    ) -> None:
        self.steps = list(steps)
        self.policy = policy or RetryPolicy()
        self.jitter = jitter
        self.requests: list[httpx2.Request] = []
        self.sleeps: list[float] = []
        self.now = 100.0

    def _handle(self, request: httpx2.Request) -> httpx2.Response:
        self.requests.append(request)
        self.now += REQUEST_SECONDS
        step = self.steps.pop(0)
        if isinstance(step, Exception):
            raise step
        return step

    async def _sleep(self, seconds: float) -> None:
        self.sleeps.append(seconds)
        self.now += seconds

    def _client(self, client: httpx2.AsyncClient) -> JsonClient:
        return JsonClient(
            client,
            provider="ollama",
            timeout_seconds=5.0,
            policy=self.policy,
            sleep=self._sleep,
            jitter=lambda: self.jitter,
            clock=lambda: self.now,
        )

    def post(self) -> JsonAnswer:
        async def run() -> JsonAnswer:
            transport = httpx2.MockTransport(self._handle)
            async with httpx2.AsyncClient(transport=transport, base_url=BASE_URL) as client:
                return await self._client(client).post("/api/chat", {"model": "m"}, model="m")

        return asyncio.run(run())

    def get(self) -> dict[str, object]:
        async def run() -> dict[str, object]:
            transport = httpx2.MockTransport(self._handle)
            async with httpx2.AsyncClient(transport=transport, base_url=BASE_URL) as client:
                return await self._client(client).get("/api/tags", model="m")

        return asyncio.run(run())


def ok(body: dict[str, object] | None = None) -> httpx2.Response:
    return httpx2.Response(200, json=body if body is not None else {"done": True})


def test_a_success_takes_one_attempt_and_its_latency_is_measured() -> None:
    scripted = Scripted(ok({"message": "hi"}))

    answer = scripted.post()

    assert answer.body == {"message": "hi"}
    assert answer.attempts == 1
    assert answer.latency_ms == pytest.approx(REQUEST_SECONDS * 1000)
    assert scripted.sleeps == []


@pytest.mark.parametrize("status", [429, 500, 502, 503])
def test_429_and_5xx_answers_are_retried_with_exponential_backoff(status: int) -> None:
    scripted = Scripted(httpx2.Response(status), httpx2.Response(status), ok())

    answer = scripted.post()

    assert answer.attempts == 3
    assert scripted.sleeps == [0.5, 1.0]
    # The latency covers every attempt and every wait.
    assert answer.latency_ms == pytest.approx((3 * REQUEST_SECONDS + 1.5) * 1000)


def test_the_jitter_scales_the_wait() -> None:
    scripted = Scripted(httpx2.Response(503), ok(), jitter=0.2)

    scripted.post()

    assert scripted.sleeps == [pytest.approx(0.1)]


def test_the_wait_is_capped() -> None:
    policy = RetryPolicy(max_attempts=5, base_delay=4.0, max_delay=6.0)
    scripted = Scripted(*(httpx2.Response(503) for _ in range(4)), ok(), policy=policy)

    scripted.post()

    assert scripted.sleeps == [4.0, 6.0, 6.0, 6.0]


def test_retry_after_lengthens_the_wait_up_to_the_cap() -> None:
    scripted = Scripted(
        httpx2.Response(429, headers={"Retry-After": "3"}),
        httpx2.Response(429, headers={"Retry-After": "60"}),
        httpx2.Response(429, headers={"Retry-After": "soon"}),
        ok(),
        policy=RetryPolicy(max_attempts=4),
    )

    scripted.post()

    # 3 s instead of 0.5; 60 s capped at 8; a value that is not seconds leaves the backoff's 2 s.
    assert scripted.sleeps == [3.0, 8.0, 2.0]


def test_after_the_last_attempt_the_error_says_how_many_there_were() -> None:
    scripted = Scripted(*(httpx2.Response(500) for _ in range(3)))

    with pytest.raises(ModelUnavailableError) as raised:
        scripted.post()

    assert raised.value.attempts == 3
    assert str(raised.value) == "ollama model 'm': answered 500 3 times"
    assert len(scripted.sleeps) == 2


@pytest.mark.parametrize("status", [400, 401, 404, 413, 422])
def test_other_4xx_answers_are_not_retried(status: int) -> None:
    scripted = Scripted(httpx2.Response(status, json={"error": "model 'm' not found"}))

    with pytest.raises(ModelRejectedError) as raised:
        scripted.post()

    assert raised.value.attempts == 1
    assert str(raised.value) == f"ollama model 'm': answered {status}"
    assert len(scripted.requests) == 1
    assert scripted.sleeps == []


def test_timeouts_are_retried_then_reported() -> None:
    scripted = Scripted(*(httpx2.ReadTimeout("slow") for _ in range(3)))

    with pytest.raises(ModelTimeoutError) as raised:
        scripted.post()

    assert raised.value.attempts == 3
    assert len(scripted.requests) == 3


def test_a_timeout_followed_by_an_answer_succeeds() -> None:
    assert Scripted(httpx2.ReadTimeout("slow"), ok()).post().attempts == 2


def test_a_connection_error_is_not_retried() -> None:
    scripted = Scripted(httpx2.ConnectError("refused"))

    with pytest.raises(ModelUnavailableError) as raised:
        scripted.post()

    assert str(raised.value) == "ollama model 'm': could not be reached (ConnectError)"
    assert scripted.sleeps == []


@pytest.mark.parametrize(
    "response",
    [httpx2.Response(200, text="not json"), httpx2.Response(200, json=[1, 2])],
    ids=["not json", "a list"],
)
def test_an_answer_that_is_not_a_json_object_is_an_output_error(response: httpx2.Response) -> None:
    with pytest.raises(ModelOutputError):
        Scripted(response).post()


def test_every_request_carries_the_timeout() -> None:
    scripted = Scripted(ok())

    scripted.post()

    timeout = scripted.requests[0].extensions["timeout"]
    assert set(timeout.values()) == {5.0}


def test_a_retry_logs_a_warning_with_no_payload(caplog: pytest.LogCaptureFixture) -> None:
    scripted = Scripted(httpx2.Response(503), ok())

    with caplog.at_level(logging.WARNING, logger="ticketflow_ai.llm"):
        scripted.post()

    [record] = caplog.records
    fields = vars(record)
    assert record.getMessage() == "Model call retried"
    assert (fields["provider"], fields["model"], fields["attempt"]) == ("ollama", "m", 1)
    assert (fields["reason"], fields["delaySeconds"]) == ("503", 0.5)


def test_get_makes_one_attempt() -> None:
    scripted = Scripted(httpx2.Response(503))

    with pytest.raises(ModelUnavailableError):
        scripted.get()

    assert len(scripted.requests) == 1


def test_get_reports_a_4xx_as_rejected() -> None:
    with pytest.raises(ModelRejectedError):
        Scripted(httpx2.Response(404)).get()


def test_get_returns_the_json_object() -> None:
    assert Scripted(ok({"models": []})).get() == {"models": []}


def test_the_backoff_doubles_from_the_base_delay() -> None:
    policy = RetryPolicy(base_delay=0.5, max_delay=8.0)

    assert [policy.delay(retry, lambda: 1.0) for retry in range(1, 7)] == [
        0.5,
        1.0,
        2.0,
        4.0,
        8.0,
        8.0,
    ]


def test_usage_is_logged_as_numbers_only(caplog: pytest.LogCaptureFixture) -> None:
    usage = Usage("ollama", "qwen3:1.7b", "smoke", 12, 34, 56.78, 2)

    with caplog.at_level(logging.INFO, logger="ticketflow_ai.llm"):
        log_usage(usage, "chat")

    [record] = caplog.records
    fields = vars(record)
    assert record.getMessage() == "Model call"
    assert {name: fields[name] for name in ("provider", "model", "operation", "purpose")} == {
        "provider": "ollama",
        "model": "qwen3:1.7b",
        "operation": "chat",
        "purpose": "smoke",
    }
    assert (fields["inputTokens"], fields["outputTokens"], fields["attempts"]) == (12, 34, 2)
    assert (fields["latencyMs"], fields["cost"]) == (56.8, "0")
