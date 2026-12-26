"""`uv run ticketflow-ai-eval`: runs the evaluation's cases through the service's own code, and
makes a report from the results (AD-14).

    ticketflow-ai-eval run --suite retrieval --suite answers --out evaluation/reports/<name>
    ticketflow-ai-eval report evaluation/reports/<name>

`run` uses the models of the TICKETFLOW_AI_* settings, the fake ones by default, and writes one JSON
file for each suite as it goes, so a run cut short keeps what it had. It needs no database and no
TicketFlow API. `report` calls no model: it writes report.md from those files.

Exit codes: 0 completed, 1 a suite could not go on, 2 invalid settings or arguments.
"""

import argparse
import asyncio
import json
import re
import shutil
import subprocess
import sys
import time
from collections.abc import Sequence
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

from pydantic import ValidationError

from ..llm.errors import ModelError
from ..llm.factory import Models, open_models
from ..llm.ollama import task_prefixes
from ..logs import configure_logging
from ..settings import ModelSettings, describe_errors
from .dataset import VERSION, Dataset, load
from .report import render
from .suites import EMBEDDING_SUITES, SUITES, Setup, run, size

DATASET = Path("evaluation/dataset")
FAKE = "fake"


def parse_arguments(argv: Sequence[str] | None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        prog="ticketflow-ai-eval", description="Evaluate the AI service on its synthetic cases."
    )
    parser.add_argument("--dataset", type=Path, default=DATASET)
    commands = parser.add_subparsers(dest="command", required=True)
    runs = commands.add_parser("run", help="Run suites, and write their raw results.")
    runs.add_argument("--suite", action="append", choices=SUITES, required=True)
    runs.add_argument("--out", type=Path, required=True, help="The folder for the results.")
    runs.add_argument("--repeat", type=int, default=1, choices=range(1, 11), metavar="N")
    runs.add_argument(
        "--min-similarity",
        type=float,
        help="For passages. Default: the service's own, 0.6, or 0.1 with the fake.",
    )
    runs.add_argument(
        "--time-limit", type=float, default=180.0, help="Seconds for each run (default 180)."
    )
    runs.add_argument("--answers", type=Path, help="For the judge: a results file of answers.")
    reports = commands.add_parser("report", help="Write report.md from the results of a folder.")
    reports.add_argument("folder", type=Path)
    return parser.parse_args(argv)


def main(argv: Sequence[str] | None = None) -> int:
    arguments = parse_arguments(argv)
    if arguments.command == "report":
        return _report(arguments.folder, load(arguments.dataset))
    if "judge" in arguments.suite and arguments.answers is None:
        sys.stderr.write("The judge needs --answers.\n")
        return 2
    try:
        settings = ModelSettings()
    except ValidationError as error:
        sys.stderr.write(describe_errors(error) + "\n")
        return 2
    configure_logging("WARNING", sys.stderr)
    return asyncio.run(_run(arguments, settings, load(arguments.dataset)))


async def _run(arguments: argparse.Namespace, settings: ModelSettings, dataset: Dataset) -> int:
    least = arguments.min_similarity
    if least is None:
        least = 0.1 if settings.embedding_provider == FAKE else 0.6
    arguments.out.mkdir(parents=True, exist_ok=True)
    async with open_models(settings) as models:
        setup = Setup(
            dataset, models.chat, models.embedder, least, arguments.time_limit, arguments.answers
        )
        for suite in arguments.suite:
            if not await _suite(suite, setup, models, arguments):
                return 1
    return 0


async def _suite(suite: str, setup: Setup, models: Models, arguments: argparse.Namespace) -> bool:
    model = models.embedder if suite in EMBEDDING_SUITES else models.chat
    name = f"{suite}-{re.sub(r'[^A-Za-z0-9.-]+', '-', model.model)}.json"
    path: Path = arguments.out / name
    commit, clean = _commit()
    content: dict[str, Any] = {
        "suite": suite,
        "startedAt": datetime.now(UTC).isoformat(timespec="seconds"),
        "finishedAt": None,
        "commit": commit,
        "codeAsCommitted": clean,
        "dataset": {"version": VERSION, "digest": setup.dataset.digest},
        "embedding": {
            "provider": models.embedder.provider,
            "model": models.embedder.model,
            "prefixes": list(task_prefixes(models.embedder.model))
            if models.embedder.provider == "ollama"
            else None,
        },
        "chat": None
        if suite in EMBEDDING_SUITES
        else {"provider": models.chat.provider, "model": models.chat.model},
        "minSimilarity": None if suite in {*EMBEDDING_SUITES, "judge"} else setup.min_similarity,
        "timeLimitSeconds": setup.time_limit_seconds,
        "repetitions": arguments.repeat,
        "expectedResults": size(suite, setup.dataset, setup.answers) * arguments.repeat,
        "seconds": 0.0,
        "error": None,
        "cases": [],
    }
    started = time.perf_counter()
    try:
        for repetition in range(1, arguments.repeat + 1):
            async for case in run(suite, setup):
                content["cases"].append({"repetition": repetition, **case})
                content["seconds"] = round(time.perf_counter() - started, 1)
                _write(path, content)
    except ModelError as error:
        # Only what no case can count: the corpus could not be embedded, for example.
        content["error"] = f"{error.code}: the model {error.model} {error.reason}"
        sys.stderr.write(f"{suite}: {content['error']}\n")
    else:
        content["finishedAt"] = datetime.now(UTC).isoformat(timespec="seconds")
    _write(path, content)
    return content["error"] is None


def _write(path: Path, content: dict[str, Any]) -> None:
    text = json.dumps(content, ensure_ascii=False, indent=1) + "\n"
    path.write_text(text, encoding="utf-8", newline="\n")


def _commit() -> tuple[str | None, bool | None]:
    """The commit the code is at, and whether the code and the cases are as committed."""
    git = shutil.which("git")
    if git is None:
        return None, None

    def ask(*arguments: str) -> str | None:
        done = subprocess.run([git, *arguments], capture_output=True, text=True, check=False)  # noqa: S603
        return done.stdout.strip() if done.returncode == 0 else None

    changed = ask("status", "--porcelain", "--", "src", "evaluation/dataset", "uv.lock")
    return ask("rev-parse", "HEAD"), None if changed is None else not changed


def _report(folder: Path, dataset: Dataset) -> int:
    paths = sorted(folder.glob("*.json"))
    if not paths:
        sys.stderr.write(f"There are no results in {folder}.\n")
        return 2
    runs = [json.loads(path.read_text(encoding="utf-8")) for path in paths]
    if any(run["dataset"]["digest"] != dataset.digest for run in runs):
        sys.stderr.write("Some results are of other cases than those of the dataset.\n")
        return 2
    text = render(dataset, [(path.name, run) for path, run in zip(paths, runs, strict=True)])
    (folder / "report.md").write_text(text, encoding="utf-8", newline="\n")
    return 0
