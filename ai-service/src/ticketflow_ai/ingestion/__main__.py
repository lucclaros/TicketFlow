"""ticketflow-ai-worker: runs the ingestion worker until Ctrl+C stops it. A job it was working on
is claimed again once TICKETFLOW_AI_JOB_TIMEOUT_SECONDS have passed."""

import asyncio
import logging
import sys
from collections.abc import Awaitable, Callable

from pydantic import ValidationError

from ..database import open_pool
from ..llm.factory import ollama_calls, ollama_client, open_models
from ..llm.ollama import unload
from ..logs import configure_logging
from ..settings import WorkerSettings, describe_errors
from .loop import run_with_database
from .store import JobStore
from .worker import Worker

log = logging.getLogger("ticketflow_ai.ingestion")


def main() -> None:
    try:
        settings = WorkerSettings()
    except ValidationError as error:
        sys.stderr.write(describe_errors(error) + "\n")
        raise SystemExit(2) from None
    if settings.database_url is None:
        sys.stderr.write(
            "Invalid AI service settings:\n  TICKETFLOW_AI_DATABASE_URL: the worker needs it\n"
        )
        raise SystemExit(2)

    configure_logging(settings.log_level)
    try:
        run_with_database(run(settings, settings.database_url.get_secret_value()))
    except KeyboardInterrupt:
        log.info("Ingestion worker stopped")


async def run(settings: WorkerSettings, database_url: str) -> None:
    async with open_models(settings) as models, ollama_client(settings) as client:
        embedder = models.embedder
        idle: Callable[[], Awaitable[None]] | None = None
        if settings.embedding_provider == "ollama":
            calls = ollama_calls(settings, client)
            model = settings.embedding_model

            async def unload_embedder() -> None:
                # Frees the model's memory once the queue is empty (D-010).
                await unload(calls, model)

            idle = unload_embedder

        # No connection at start: the loop waits for a database that is not up yet.
        pool = await open_pool(database_url, max_size=2)
        try:
            store = JobStore(
                pool,
                timeout_seconds=settings.job_timeout_seconds,
                max_attempts=settings.job_max_attempts,
            )
            worker = Worker(
                store,
                embedder,
                poll_seconds=settings.worker_poll_seconds,
                model_wait_seconds=settings.job_model_wait_seconds,
                idle=idle,
            )
            log.info(
                "Ingestion worker started",
                extra={"provider": embedder.provider, "model": embedder.model},
            )
            await worker.run(asyncio.Event())
        finally:
            await pool.close()


if __name__ == "__main__":
    main()
