"""`uv run ticketflow-ai-smoke`: one chat call, one embedding check and the tool-calling scenario,
against the real local Ollama (P1.2). The JSON report goes to standard output or to `--report`,
and the usage log lines go to standard error.

Exit codes: 0 completed, 1 a step failed, 2 invalid settings or arguments, 3 refused because free
physical memory is below the minimum (D-014, D-015).

On the development laptop, a local helper starts Ollama, watches its memory and stops it (D-015). It
runs this command with the minimum that D-015 sets, and with `--require-gpu`.
"""

import argparse
import asyncio
import json
import sys
from collections.abc import Callable, Sequence
from pathlib import Path

import httpx2
from pydantic import ValidationError

from ..llm.factory import ollama_client
from ..logs import configure_logging
from ..memory import free_physical_memory
from ..settings import ModelSettings, describe_errors
from .runner import GIB, SmokeConfig, run_smoke

DEFAULT_MIN_FREE_GIB = 5.0
"""D-014's minimum for a model whose memory is not measured, when it runs on the CPU. D-015 sets a
lower one for a model on the GPU, which the helper passes."""

EXIT_CODES = {"completed": 0, "failed": 1, "refused": 3}


def parse_arguments(argv: Sequence[str] | None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        prog="ticketflow-ai-smoke",
        description="Measure the local Ollama models: latency, tokens, memory and tool calling. "
        "Uses Ollama whatever the provider settings say, and never pulls a model.",
    )
    parser.add_argument(
        "--chat-model", help="The chat model to measure. Default: TICKETFLOW_AI_CHAT_MODEL."
    )
    parser.add_argument(
        "--min-free-gib",
        type=float,
        default=DEFAULT_MIN_FREE_GIB,
        help="Free physical memory needed before a model is loaded (default %(default)s, D-014).",
    )
    parser.add_argument(
        "--require-gpu",
        action="store_true",
        help="Fail unless each model sits entirely in GPU memory, as /api/ps shows it (D-015).",
    )
    parser.add_argument(
        "--report", type=Path, help="Write the JSON report to this file, not to standard output."
    )
    return parser.parse_args(argv)


def main(
    argv: Sequence[str] | None = None,
    *,
    transport: httpx2.AsyncBaseTransport | None = None,
    free_memory: Callable[[], int | None] = free_physical_memory,
) -> int:
    """`transport` and `free_memory` replace the network and the system in tests."""
    arguments = parse_arguments(argv)
    try:
        settings = ModelSettings()
    except ValidationError as error:
        sys.stderr.write(describe_errors(error) + "\n")
        return 2

    configure_logging("INFO", sys.stderr)
    config = SmokeConfig(
        chat_model=arguments.chat_model or settings.chat_model,
        embedding_model=settings.embedding_model,
        min_free_bytes=int(arguments.min_free_gib * GIB),
        require_gpu=arguments.require_gpu,
    )

    async def run() -> dict[str, object]:
        async with ollama_client(settings, transport=transport) as client:
            return await run_smoke(settings, client, config, free_memory=free_memory)

    report = asyncio.run(run())
    text = json.dumps(report, indent=2, ensure_ascii=False) + "\n"
    if arguments.report is None:
        sys.stdout.write(text)
    else:
        arguments.report.write_text(text, encoding="utf-8")
    if "error" in report:
        sys.stderr.write(f"{report['error']}\n")
    return EXIT_CODES[str(report["result"])]
