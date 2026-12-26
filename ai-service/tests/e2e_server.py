"""The AI service and its ingestion worker for the end-to-end journey (T-026), in one process:
`python -m tests.e2e_server`, from `ai-service`.

Everything is the real code, except the models. The embeddings are the fake provider's, and the chat
model is a script that says so in each of its texts. Its runs count as simulated in the metrics.
"""

import asyncio
import contextlib
import json
import os
from collections.abc import Sequence
from typing import Any

import uvicorn
from pydantic import HttpUrl, SecretStr

from ticketflow_ai.app import create_app
from ticketflow_ai.ingestion.__main__ import run as run_worker
from ticketflow_ai.ingestion.loop import run_with_database
from ticketflow_ai.llm.fake import PROVIDER, FakeChatModel, ReceivedCall, Reply
from ticketflow_ai.llm.types import ChatResult, JsonObject, Message, ToolCall, ToolSpec
from ticketflow_ai.logs import configure_logging
from ticketflow_ai.services import Overrides
from ticketflow_ai.settings import Settings

PORT = 8091
"""Not the service's own, so a development one can keep running."""


def simulated_reply(call: ReceivedCall) -> Reply:
    """What the journey needs of each kind of run. A repair gets the same answer again."""
    match call.purpose.removesuffix("_repair"):
        case "answer":
            return _json(answerable=True, answer="Simulated answer.", citations=[1])
        case "analysis":
            sources = json.loads(call.messages[1].content)["sources"]
            step = {"text": "Simulated step.", "citations": [1] if sources else []}
            return _json(
                summary="Simulated summary.",
                intent="Simulated intent.",
                category="Network",
                priority="High",
                missing_information=[],
                escalate=False,
                escalation_reason="",
                resolution_steps=[step],
                draft_reply="Simulated reply.",
            )
        case "triage":
            return _next_action(call)
    raise ValueError(f"The journey has no script for {call.purpose}.")


def _json(**values: Any) -> Reply:
    return Reply(json.dumps(values))


def _next_action(call: ReceivedCall) -> Reply:
    """Goes through a list of actions, one step for each result it has, and ends."""
    title = json.loads(call.messages[1].content)["ticket"]["title"]
    actions: list[tuple[str, JsonObject]] = [
        ("search_knowledge_base", {"query": title}),
        (
            "classify_ticket",
            {"category": "Network", "priority": "High", "reason": "Simulated reason."},
        ),
        ("add_internal_note", {"body": "Simulated note.", "reason": "Simulated reason."}),
        (
            "create_github_issue",
            {
                "title": f"Simulated issue: {title}",
                "body": "Simulated fault. Ask rita@example.com or @octocat.",
                "reason": "Simulated reason.",
            },
        ),
    ]
    if title.startswith("Outage"):
        actions = [
            (
                "classify_ticket",
                {"category": "Network", "priority": "Urgent", "reason": "Simulated reason."},
            ),
            ("escalate_ticket", {"reason": "Simulated outage. @everyone"}),
        ]
    done = sum(message.role == "tool" for message in call.messages)
    if done == len(actions):
        return Reply("Simulated words of the agent.")
    name, arguments = actions[done]
    return Reply(tool_calls=(ToolCall(name, arguments),))


class SimulatedChatModel:
    """The fake chat model, with a script that never runs out."""

    provider = PROVIDER
    model = "fake-e2e"

    async def chat(
        self,
        messages: Sequence[Message],
        *,
        purpose: str,
        tools: Sequence[ToolSpec] = (),
        output_schema: JsonObject | None = None,
    ) -> ChatResult:
        model = FakeChatModel([simulated_reply], model=self.model)
        return await model.chat(messages, purpose=purpose, tools=tools, output_schema=output_schema)


async def serve(settings: Settings, database_url: str) -> None:
    app = create_app(settings, Overrides(chat=SimulatedChatModel()))
    server = uvicorn.Server(
        uvicorn.Config(app, host=settings.host, port=settings.port, log_config=None)
    )
    worker = asyncio.create_task(run_worker(settings, database_url))
    try:
        await server.serve()
    finally:
        worker.cancel()
        with contextlib.suppress(asyncio.CancelledError):
            await worker


def main() -> None:
    database_url = os.environ["E2E_AI_DATABASE_URL"]
    # Without the .env of development, which can name another database or real models.
    settings = Settings(
        _env_file=None,
        service_key=SecretStr(os.environ["E2E_AI_SERVICE_KEY"]),
        port=PORT,
        api_url=HttpUrl("http://localhost:5080"),
        database_url=SecretStr(database_url),
        chat_provider="fake",
        embedding_provider="fake",
        worker_poll_seconds=0.5,
    )
    configure_logging(settings.log_level)
    with contextlib.suppress(KeyboardInterrupt):
        run_with_database(serve(settings, database_url))


if __name__ == "__main__":
    main()
