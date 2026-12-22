import asyncio
import json
from pathlib import Path
from typing import Any

import httpx2
import pytest

from ticketflow_ai.llm.errors import ModelTimeoutError
from ticketflow_ai.llm.fake import FakeChatModel, Reply
from ticketflow_ai.llm.types import ToolCall
from ticketflow_ai.settings import ModelSettings
from ticketflow_ai.smoke import main
from ticketflow_ai.smoke.cases import (
    CASES,
    FINAL_ANSWER,
    TICKET_A,
    TICKET_B,
    TICKET_C,
    TOOLS,
    Case,
    conversation,
    run_case,
    structured_prompt,
)
from ticketflow_ai.smoke.runner import GIB, SmokeConfig, run_smoke, tagged

from .fake_ollama import BASE_URL, FakeOllama, chat_route

CHAT = "qwen3:1.7b"
EMBEDDING = "nomic-embed-text"
TOOL_NAMES = [tool.name for tool in TOOLS]

# Made-up round sizes, in bytes.
SIZES = {tagged(CHAT): 3_000_000_000, tagged(EMBEDDING): 600_000_000}
SIZES_ON_DISK = {tagged(CHAT): 2_000_000_000, tagged(EMBEDDING): 300_000_000}

CORRECT_ARGUMENTS: dict[str, dict[str, Any]] = {
    "ticket details": {"ticket_id": TICKET_A},
    "ticket history": {"ticket_id": TICKET_B},
    "ticket search": {"query": "VPN disconnections", "status": "Open"},
    "knowledge-base search": {"query": "reset a forgotten password"},
    "second step": {"query": "printer error E-104"},
}
FAREWELL = "You're welcome."


def case_for(messages: list[dict[str, Any]]) -> Case:
    [case] = [case for case in CASES if case.request == messages[1]["content"]]
    return case


class SmokeOllama(FakeOllama):
    """A well-behaved Ollama for the whole run: the models are pulled, the embedder puts the
    password article nearest to the query, and the chat model gets every case right. A loaded
    model has `vram_share` of its memory on the GPU. After an unload, a model stays listed by
    /api/ps for `linger` more reads."""

    def __init__(
        self,
        *,
        pulled: tuple[str, ...] = (CHAT, EMBEDDING),
        vram_share: float = 1.0,
        linger: int = 0,
    ) -> None:
        super().__init__()
        self.pulled = [tagged(model) for model in pulled]
        self.vram_share = vram_share
        self.linger = linger
        self.loaded: set[str] = set()
        self.unloading: dict[str, int] = {}
        self.routes |= {
            "/api/version": lambda body: httpx2.Response(200, json={"version": "0.0.test"}),
            "/api/tags": self._tags,
            "/api/embed": self._embed,
            "/api/chat": self._chat,
            "/api/ps": self._ps,
            "/api/generate": self._generate,
        }

    def _tags(self, body: dict[str, Any]) -> httpx2.Response:
        models = [{"name": name, "size": SIZES_ON_DISK.get(name, 1)} for name in self.pulled]
        return httpx2.Response(200, json={"models": models})

    def _embed(self, body: dict[str, Any]) -> httpx2.Response:
        self.loaded.add(tagged(body["model"]))

        def vector(text: str) -> list[float]:
            values = [0.0] * 768
            values[0 if "password" in text else 1 if "Printer" in text else 2] = 1.0
            return values

        texts = body["input"]
        return httpx2.Response(
            200,
            json={"embeddings": [vector(text) for text in texts], "prompt_eval_count": len(texts)},
        )

    def _chat(self, body: dict[str, Any]) -> httpx2.Response:
        self.loaded.add(tagged(body["model"]))
        message: dict[str, Any]
        if "tools" in body:
            case = case_for(body["messages"])
            if case.expected_tool is None:
                message = {"role": "assistant", "content": FAREWELL}
            else:
                call = {"name": case.expected_tool, "arguments": CORRECT_ARGUMENTS[case.name]}
                message = {"role": "assistant", "content": "", "tool_calls": [{"function": call}]}
        elif "format" in body:
            case = case_for(body["messages"])
            action = {
                "action": case.expected_tool or FINAL_ANSWER,
                "arguments": CORRECT_ARGUMENTS.get(case.name, {"answer": FAREWELL}),
            }
            message = {"role": "assistant", "content": json.dumps(action)}
        else:
            message = {"role": "assistant", "content": "Check whether the account is locked."}
        return chat_route(message)(body)

    def _ps(self, body: dict[str, Any]) -> httpx2.Response:
        for name, reads_left in list(self.unloading.items()):
            if reads_left == 0:
                self.loaded.discard(name)
                del self.unloading[name]
            else:
                self.unloading[name] = reads_left - 1
        models = [
            {
                "name": name,
                "size": SIZES[name],
                "size_vram": int(SIZES[name] * self.vram_share),
                "context_length": 4096,
            }
            for name in sorted(self.loaded)
        ]
        return httpx2.Response(200, json={"models": models})

    def _generate(self, body: dict[str, Any]) -> httpx2.Response:
        name = tagged(body["model"])
        if body.get("keep_alive") == 0 and name in self.loaded:
            self.unloading[name] = self.linger
        return httpx2.Response(200, json={"done": True, "done_reason": "unload"})


def smoke(
    fake: FakeOllama,
    *,
    free: int | None = 8 * GIB,
    sleeps: list[float] | None = None,
    require_gpu: bool = False,
) -> dict[str, Any]:
    # One attempt per call: no test waits for a real backoff.
    settings = ModelSettings(_env_file=None, model_max_attempts=1)
    config = SmokeConfig(
        chat_model=CHAT,
        embedding_model=EMBEDDING,
        min_free_bytes=5 * GIB,
        require_gpu=require_gpu,
    )

    async def sleep(seconds: float) -> None:
        if sleeps is not None:
            sleeps.append(seconds)

    async def run() -> dict[str, Any]:
        async with httpx2.AsyncClient(transport=fake.transport(), base_url=BASE_URL) as client:
            return await run_smoke(settings, client, config, free_memory=lambda: free, sleep=sleep)

    return asyncio.run(run())


def test_a_full_run_reports_every_measurement() -> None:
    fake = SmokeOllama()

    report = smoke(fake)

    assert report["result"] == "completed"
    assert "error" not in report
    assert report["ollama"] == {"url": "http://127.0.0.1:11434/", "version": "0.0.test"}
    assert report["models"] == {CHAT: {"sizeOnDiskGiB": 1.86}, EMBEDDING: {"sizeOnDiskGiB": 0.28}}
    assert report["embedding"]["dimensions"] == 768
    assert report["embedding"]["nearestIsExpected"] is True
    assert report["embedding"]["similarities"] == [1.0, 0.0, 0.0]
    assert report["chat"]["answer"] == "Check whether the account is locked."
    assert (report["chat"]["inputTokens"], report["chat"]["outputTokens"]) == (21, 7)
    assert report["memory"]["models"] == {
        EMBEDDING: {"sizeGiB": 0.56, "vramGiB": 0.56, "onGpu": True, "contextLength": 4096},
        CHAT: {"sizeGiB": 2.79, "vramGiB": 2.79, "onGpu": True, "contextLength": 4096},
    }
    assert report["settings"] == {
        "timeoutSeconds": 120.0,
        "maxAttempts": 1,
        "keepAliveSeconds": 120,
        "think": False,
    }
    assert report["memory"]["requiredFreeGiB"] == 5.0
    assert report["memory"]["freeAtStartGiB"] == 8.0
    for mode in ("native", "structured"):
        summary = report["toolCalling"][mode]
        assert (summary["cases"], summary["correct"]) == (6, 6)
        assert (summary["toolCalls"], summary["validToolCalls"]) == (5, 5)
        assert [entry["outcome"] for entry in summary["results"]] == ["correct"] * 6
    assert report["unload"] == {"requested": [CHAT, EMBEDDING], "stillLoaded": []}


def test_every_model_request_keeps_the_model_for_at_most_two_minutes() -> None:
    fake = SmokeOllama()

    smoke(fake)

    model_requests = fake.bodies("/api/chat") + fake.bodies("/api/embed")
    assert len(model_requests) == 1 + 2 * len(CASES) + 2
    assert {body["keep_alive"] for body in model_requests} == {"120s"}
    assert fake.bodies("/api/generate") == [
        {"model": CHAT, "keep_alive": 0},
        {"model": EMBEDDING, "keep_alive": 0},
    ]
    assert "/api/pull" not in fake.paths()


@pytest.mark.parametrize("free", [2 * GIB, None], ids=["2 GiB", "unknown"])
def test_low_or_unknown_free_memory_refuses_before_any_request(free: int | None) -> None:
    fake = SmokeOllama()

    report = smoke(fake, free=free)

    assert report["result"] == "refused"
    assert "required before a model is loaded (D-014, D-015)" in report["error"]
    assert fake.sent == []


def test_a_model_that_is_not_pulled_stops_the_run_and_is_not_pulled() -> None:
    fake = SmokeOllama(pulled=(EMBEDDING,))

    report = smoke(fake)

    assert report["result"] == "failed"
    assert report["error"] == (
        f"Not pulled: {CHAT}. The smoke command never pulls a model (D-008)."
    )
    assert fake.paths() == ["/api/version", "/api/tags"]
    assert "unload" not in report


def test_both_models_are_unloaded_when_a_step_fails() -> None:
    fake = SmokeOllama()
    fake.routes["/api/chat"] = lambda body: httpx2.Response(400, json={"error": "bad request"})

    report = smoke(fake)

    assert report["result"] == "failed"
    assert report["error"] == f"ollama model '{CHAT}': answered 400"
    assert [body["model"] for body in fake.bodies("/api/generate")] == [CHAT, EMBEDDING]
    assert report["unload"] == {"requested": [CHAT, EMBEDDING], "stillLoaded": []}


def test_the_unload_check_waits_until_ollama_no_longer_lists_the_models() -> None:
    sleeps: list[float] = []

    report = smoke(SmokeOllama(linger=2), sleeps=sleeps)

    assert report["unload"]["stillLoaded"] == []
    assert sleeps == [1.0, 1.0]


def test_a_model_still_listed_after_every_check_is_reported() -> None:
    sleeps: list[float] = []

    report = smoke(SmokeOllama(linger=100), sleeps=sleeps)

    assert report["unload"]["stillLoaded"] == [CHAT, EMBEDDING]
    assert len(sleeps) == 9


def test_require_gpu_stops_the_run_when_a_model_is_partly_in_ram() -> None:
    fake = SmokeOllama(vram_share=0.5)

    report = smoke(fake, require_gpu=True)

    assert report["result"] == "failed"
    assert report["error"] == (
        f"{EMBEDDING} is not entirely on the GPU: 0.28 of 0.56 GiB in GPU memory (D-015)."
    )
    assert fake.bodies("/api/chat") == []
    assert report["unload"]["stillLoaded"] == []


def test_without_require_gpu_a_model_partly_in_ram_is_recorded() -> None:
    report = smoke(SmokeOllama(vram_share=0.5))

    assert report["result"] == "completed"
    placement = report["memory"]["models"]
    assert {model: place["onGpu"] for model, place in placement.items()} == {
        EMBEDDING: False,
        CHAT: False,
    }


def test_require_gpu_needs_ollama_to_list_the_model() -> None:
    fake = SmokeOllama()
    fake.routes["/api/ps"] = lambda body: httpx2.Response(200, json={"models": []})

    report = smoke(fake, require_gpu=True)

    assert report["result"] == "failed"
    assert report["error"] == (
        f"{EMBEDDING} is not listed by /api/ps after its first request (D-015)."
    )


DETAILS = CASES[0]
NO_TOOL = CASES[5]


def outcome(case: Case, mode: str, reply: Reply) -> str:
    result = asyncio.run(
        run_case(FakeChatModel([reply]), case, "native" if mode == "native" else "structured")
    )
    return result.outcome


def calls(*items: tuple[str, dict[str, Any]]) -> Reply:
    return Reply(tool_calls=tuple(ToolCall(name, arguments) for name, arguments in items))


@pytest.mark.parametrize(
    ("reply", "expected"),
    [
        (calls(("get_ticket_details", {"ticket_id": TICKET_A})), "correct"),
        (calls(("get_ticket_history", {"ticket_id": TICKET_A})), "wrong_tool"),
        (calls(("delete_ticket", {"ticket_id": TICKET_A})), "wrong_tool"),
        (calls(("get_ticket_details", {"ticket_id": 42})), "invalid_arguments"),
        (calls(("get_ticket_details", {"id": TICKET_A})), "invalid_arguments"),
        (calls(("get_ticket_details", {"ticket_id": TICKET_B})), "wrong_arguments"),
        (Reply("I cannot see tickets."), "no_call"),
        (
            calls(
                ("get_ticket_details", {"ticket_id": TICKET_A}),
                ("get_ticket_history", {"ticket_id": TICKET_A}),
            ),
            "correct",
        ),
    ],
    ids=[
        "right call",
        "another tool",
        "unknown tool",
        "argument of the wrong type",
        "unknown argument",
        "another ticket",
        "no call",
        "right call first",
    ],
)
def test_native_calls_are_judged_on_the_first_call(reply: Reply, expected: str) -> None:
    assert outcome(DETAILS, "native", reply) == expected


@pytest.mark.parametrize(
    ("reply", "expected"),
    [
        (Reply(FAREWELL), "correct"),
        (calls(("search_tickets", {"query": "thanks"})), "unexpected_call"),
    ],
)
def test_the_no_tool_case_wants_a_plain_answer(reply: Reply, expected: str) -> None:
    assert outcome(NO_TOOL, "native", reply) == expected


def action(name: str, arguments: dict[str, Any]) -> Reply:
    return Reply(json.dumps({"action": name, "arguments": arguments}))


@pytest.mark.parametrize(
    ("case", "reply", "expected"),
    [
        (DETAILS, action("get_ticket_details", {"ticket_id": TICKET_A}), "correct"),
        (DETAILS, action(FINAL_ANSWER, {"answer": "No."}), "no_call"),
        (DETAILS, Reply("not json"), "invalid_output"),
        (DETAILS, Reply('{"action": "get_ticket_details"}'), "invalid_output"),
        (DETAILS, Reply('["get_ticket_details"]'), "invalid_output"),
        (NO_TOOL, action(FINAL_ANSWER, {"answer": FAREWELL}), "correct"),
        (NO_TOOL, action(FINAL_ANSWER, {}), "invalid_arguments"),
        (NO_TOOL, action("search_tickets", {"query": "thanks"}), "unexpected_call"),
    ],
    ids=[
        "right action",
        "final answer instead of a tool",
        "not json",
        "no arguments",
        "not an object",
        "final answer",
        "final answer without an answer",
        "a tool instead of the final answer",
    ],
)
def test_structured_actions_are_judged(case: Case, reply: Reply, expected: str) -> None:
    assert outcome(case, "structured", reply) == expected


def test_only_known_tools_with_valid_arguments_count_as_valid_calls() -> None:
    reply = calls(
        ("get_ticket_details", {"ticket_id": TICKET_A}),
        ("get_ticket_details", {"ticket_id": 7}),
        ("delete_ticket", {"ticket_id": TICKET_A}),
    )

    result = asyncio.run(run_case(FakeChatModel([reply]), DETAILS, "native"))

    assert result.calls == ("get_ticket_details", "get_ticket_details", "delete_ticket")
    assert result.valid_calls == 1


def test_a_model_error_is_recorded_as_the_cases_outcome() -> None:
    model = FakeChatModel([ModelTimeoutError("timed out 3 times", provider="ollama", model=CHAT)])

    result = asyncio.run(run_case(model, DETAILS, "native"))

    assert (result.outcome, result.error, result.usage) == ("error", "timed out 3 times", None)


def test_each_mode_offers_the_tools_its_own_way() -> None:
    model = FakeChatModel([Reply("x"), Reply("{}")])

    asyncio.run(run_case(model, DETAILS, "native"))
    asyncio.run(run_case(model, DETAILS, "structured"))

    native, structured = model.calls
    assert [tool.name for tool in native.tools] == TOOL_NAMES
    assert native.output_schema is None
    assert structured.tools == ()
    assert structured.output_schema is not None
    enum = structured.output_schema["properties"]["action"]["enum"]
    assert enum == [*TOOL_NAMES, FINAL_ANSWER]
    prompt = structured.messages[0].content
    assert prompt == structured_prompt()
    assert all(name in prompt for name in enum)


def test_the_second_step_replays_the_first_call_in_each_modes_own_form() -> None:
    [case] = [case for case in CASES if case.prior is not None]
    assert case.prior is not None

    native = conversation(case, "native")
    structured = conversation(case, "structured")

    assert [message.role for message in native] == ["system", "user", "assistant", "tool"]
    assert native[2].tool_calls == (case.prior.call,)
    assert native[3].tool_name == "get_ticket_details"
    assert json.loads(native[3].content) == case.prior.result
    assert [message.role for message in structured] == ["system", "user", "assistant", "user"]
    assert json.loads(structured[2].content) == {
        "action": "get_ticket_details",
        "arguments": {"ticket_id": TICKET_C},
    }
    assert structured[3].content.startswith("Result of get_ticket_details: ")


@pytest.mark.usefixtures("restored_logging")
def test_the_command_writes_the_report_and_logs_usage_without_content(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    # The autouse fixture cleared every TICKETFLOW_AI_ variable: no service key is needed.
    fake = SmokeOllama()
    report_file = tmp_path / "report.json"

    code = main(
        ["--report", str(report_file)], transport=fake.transport(), free_memory=lambda: 8 * GIB
    )

    assert code == 0
    assert json.loads(report_file.read_text(encoding="utf-8"))["result"] == "completed"
    captured = capsys.readouterr()
    assert captured.out == ""
    lines = [json.loads(line) for line in captured.err.splitlines()]
    assert {line["message"] for line in lines} == {"Model call"}
    assert len(lines) == 1 + 2 * len(CASES) + 2
    assert "password" not in captured.err
    assert "locked" not in captured.err


@pytest.mark.usefixtures("restored_logging")
def test_the_command_exits_3_without_enough_free_memory(
    capsys: pytest.CaptureFixture[str],
) -> None:
    fake = SmokeOllama()

    code = main([], transport=fake.transport(), free_memory=lambda: 2 * GIB)

    assert code == 3
    captured = capsys.readouterr()
    assert json.loads(captured.out)["result"] == "refused"
    assert "(D-014, D-015)" in captured.err
    assert fake.sent == []


@pytest.mark.usefixtures("restored_logging")
def test_the_minimum_free_memory_can_be_set() -> None:
    fake = SmokeOllama()

    code = main(
        ["--min-free-gib", "1.5", "--report", "report.json"],
        transport=fake.transport(),
        free_memory=lambda: 2 * GIB,
    )

    assert code == 0


@pytest.mark.usefixtures("restored_logging")
def test_the_command_exits_1_when_a_step_fails(capsys: pytest.CaptureFixture[str]) -> None:
    fake = SmokeOllama()

    code = main(
        ["--chat-model", "missing:1b"], transport=fake.transport(), free_memory=lambda: 8 * GIB
    )

    assert code == 1
    assert "Not pulled: missing:1b." in capsys.readouterr().err


@pytest.mark.usefixtures("restored_logging")
def test_the_command_can_require_the_gpu(capsys: pytest.CaptureFixture[str]) -> None:
    fake = SmokeOllama(vram_share=0.5)

    code = main(["--require-gpu"], transport=fake.transport(), free_memory=lambda: 8 * GIB)

    assert code == 1
    assert "is not entirely on the GPU" in capsys.readouterr().err


def test_the_command_refuses_invalid_settings(
    monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    monkeypatch.setenv("TICKETFLOW_AI_MODEL_KEEP_ALIVE_SECONDS", "600")

    code = main([], transport=SmokeOllama().transport(), free_memory=lambda: 8 * GIB)

    assert code == 2
    assert "TICKETFLOW_AI_MODEL_KEEP_ALIVE_SECONDS: " in capsys.readouterr().err
