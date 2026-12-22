"""The ingestion worker (P2.2). It claims a job, reads its document's file in a child process,
embeds the chunks in batches, and replaces the document's chunks in one transaction.

One worker handles one job at a time. Several workers may run: the claim skips locked jobs, and the
unique index on the normalized hash keeps two documents with the same text from both becoming
Ready (R-006-3).

An embedding model that cannot be reached is not the document's fault: the job goes back to the
queue with its attempt given back, and the worker waits longer each time, up to five minutes. A job
still waiting for the model `model_wait_seconds` after it was queued fails, so every job ends."""

import asyncio
import contextlib
import logging
import time
import traceback
from collections.abc import Awaitable, Callable, Mapping, Sequence
from datetime import timedelta
from enum import Enum
from pathlib import Path
from typing import Protocol
from uuid import UUID

from ..llm.base import Embedder
from ..llm.errors import ModelError, ModelTimeoutError, ModelUnavailableError
from .chunking import Chunk, ChunkedDocument
from .extract import ExtractionError
from .reader import read_file
from .store import DATABASE_ERRORS, REFUSED_ERRORS, ClaimedJob, Document, Finish
from .text import text_hash

log = logging.getLogger("ticketflow_ai.ingestion")

EMBEDDING_BATCH_SIZE = 16
PURPOSE = "ingestion"
MAX_BACKOFF_SECONDS = 300.0

# What a failed job, and its document, record. None of them quotes the file.
ABANDONED = "The job stopped without an outcome, on every attempt it had."
NO_FILE = "The document has no file."
MODEL_UNREACHABLE = "The embedding model could not be reached."
GAVE_UP_ON_MODEL = (
    "The embedding model could not be reached for too long. Reindex the document once it is back."
)
MODEL_FAILED = "The embedding model refused the text, or its answer could not be used."
REFUSED = "The database refused the document's chunks."
UNEXPECTED = "The worker failed on an unexpected error. Its log names the error."


def duplicate_reason(title: str | None) -> str:
    if title is None:
        return "The text is the same as that of another document."
    return f'The text is the same as that of the document "{title}".'


class JobQueue(Protocol):
    """What the worker needs of the database: JobStore, or a fake in the tests."""

    async def give_up_on_stuck_jobs(self, reason: str) -> int: ...

    async def claim(self) -> ClaimedJob | None: ...

    async def document(self, document_id: UUID) -> Document | None: ...

    async def title_with_same_text(
        self, document_id: UUID, normalized_hash: bytes
    ) -> str | None: ...

    async def finish(
        self,
        job: ClaimedJob,
        normalized_hash: bytes,
        chunks: Sequence[Chunk],
        vectors: Sequence[Sequence[float]],
        model: str,
    ) -> Finish: ...

    async def fail(self, job: ClaimedJob, reason: str) -> bool: ...

    async def requeue(self, job: ClaimedJob, reason: str) -> bool: ...


class Step(Enum):
    IDLE = "idle"
    """There was no job."""
    DONE = "done"
    """A job ended, whatever its outcome, or turned out to be someone else's."""
    WAIT = "wait"
    """The embedding model could not be reached, and the job went back to the queue."""


class Worker:
    def __init__(
        self,
        jobs: JobQueue,
        embedder: Embedder,
        *,
        poll_seconds: float,
        model_wait_seconds: float,
        read: Callable[[bytes, str], Awaitable[ChunkedDocument]] = read_file,
        idle: Callable[[], Awaitable[None]] | None = None,
    ) -> None:
        """`model_wait_seconds` is how long after it was queued a job may still go back to the queue
        when the model cannot be reached. `read` turns a file into chunks: in a child process unless
        a test says otherwise. `idle` runs once the queue is empty again after some work, for
        example to unload the model."""
        self._jobs = jobs
        self._embedder = embedder
        self._poll_seconds = poll_seconds
        self._model_wait = timedelta(seconds=model_wait_seconds)
        self._read = read
        self._idle = idle

    async def run(self, stop: asyncio.Event) -> None:
        """Until `stop` is set. An idle worker looks for a job every `poll_seconds`. One that cannot
        reach the database or the model waits longer each time, up to MAX_BACKOFF_SECONDS."""
        failures = 0
        worked = False
        while not stop.is_set():
            try:
                step = await self.run_once()
            except DATABASE_ERRORS as error:
                failures += 1
                delay = backoff(self._poll_seconds, failures)
                log.warning(
                    "The worker could not use the database",
                    extra={"error": type(error).__name__, "retryInSeconds": delay},
                )
                await _wait(stop, delay)
                continue

            if step is Step.DONE:
                failures, worked = 0, True
            elif step is Step.WAIT:
                failures += 1
                await _wait(stop, backoff(self._poll_seconds, failures))
            else:
                failures = 0
                if worked:
                    worked = False
                    await self._went_idle()
                await _wait(stop, self._poll_seconds)

    async def run_once(self) -> Step:
        """Handles one job, if there is one. A database that cannot be used raises."""
        abandoned = await self._jobs.give_up_on_stuck_jobs(ABANDONED)
        if abandoned:
            log.warning("Ingestion jobs abandoned", extra={"jobs": abandoned})
        job = await self._jobs.claim()
        if job is None:
            return Step.IDLE

        context = {"jobId": str(job.id), "documentId": str(job.document_id), "kind": str(job.kind)}
        log.info("Ingestion job started", extra={**context, "attempt": job.attempt})
        try:
            return await self._process(job, context)
        except REFUSED_ERRORS as error:
            # This job's data, not the connection: the job fails, and the worker goes on.
            log.error("Ingestion job's data refused", extra={**context, **describe(error)})
            await self._fail(job, "refused", REFUSED, context)
        except DATABASE_ERRORS:
            raise
        except Exception as error:
            # A fault of the worker's: the job fails, and the worker goes on.
            log.error("Ingestion job hit an unexpected error", extra={**context, **describe(error)})
            await self._fail(job, "unexpected", UNEXPECTED, context)
        return Step.DONE

    async def _process(self, job: ClaimedJob, context: Mapping[str, object]) -> Step:
        started = time.monotonic()
        document = await self._jobs.document(job.document_id)
        if document is None:
            # Deleted after the claim, and its job with it.
            log.info("Ingestion job's document is gone", extra=context)
            return Step.DONE
        if document.content is None:
            await self._fail(job, "no_file", NO_FILE, context)
            return Step.DONE

        try:
            chunked = await self._read(document.content, document.content_type)
        except ExtractionError as error:
            await self._fail(job, "file", error.reason, context)
            return Step.DONE
        normalized_hash = text_hash(chunked.text)

        same = await self._jobs.title_with_same_text(job.document_id, normalized_hash)
        if same is not None:
            await self._fail(job, "duplicate", duplicate_reason(same), context)
            return Step.DONE

        try:
            vectors = await self._embed([piece.text for piece in chunked.chunks])
        except (ModelUnavailableError, ModelTimeoutError):
            if job.started_at - job.created_at >= self._model_wait:
                # Otherwise a model that never comes back would keep the job open for good.
                await self._fail(job, "model_unreachable", GAVE_UP_ON_MODEL, context)
                return Step.DONE
            if await self._jobs.requeue(job, MODEL_UNREACHABLE):
                log.warning("Ingestion job requeued: the model could not be reached", extra=context)
                return Step.WAIT
            log.warning("Ingestion job taken over or deleted: requeue dropped", extra=context)
            return Step.DONE
        except ModelError:
            await self._fail(job, "model", MODEL_FAILED, context)
            return Step.DONE

        outcome = await self._jobs.finish(
            job, normalized_hash, chunked.chunks, vectors, self._embedder.model
        )
        if outcome is Finish.DUPLICATE:
            # Another job stored the same text first (R-006-3).
            same = await self._jobs.title_with_same_text(job.document_id, normalized_hash)
            await self._fail(job, "duplicate", duplicate_reason(same), context)
        elif outcome is Finish.LOST:
            log.warning("Ingestion job taken over or deleted: result dropped", extra=context)
        else:
            log.info(
                "Ingestion job succeeded",
                extra={
                    **context,
                    "chunks": len(chunked.chunks),
                    "model": self._embedder.model,
                    "durationMs": round((time.monotonic() - started) * 1000, 1),
                },
            )
        return Step.DONE

    async def _embed(self, texts: Sequence[str]) -> list[tuple[float, ...]]:
        vectors: list[tuple[float, ...]] = []
        for first in range(0, len(texts), EMBEDDING_BATCH_SIZE):
            batch = texts[first : first + EMBEDDING_BATCH_SIZE]
            result = await self._embedder.embed_documents(batch, purpose=PURPOSE)
            vectors.extend(result.vectors)
        return vectors

    async def _fail(
        self, job: ClaimedJob, code: str, reason: str, context: Mapping[str, object]
    ) -> None:
        # The log gets a short code; the job's Error, the sentence.
        if await self._jobs.fail(job, reason):
            log.warning("Ingestion job failed", extra={**context, "reason": code})
        else:
            log.warning("Ingestion job taken over or deleted: failure dropped", extra=context)

    async def _went_idle(self) -> None:
        if self._idle is None:
            return
        try:
            await self._idle()
        except ModelError as error:
            log.warning("The model could not be unloaded", extra={"error": type(error).__name__})


def backoff(poll_seconds: float, failures: int) -> float:
    """The wait after the given number of failures in a row: it doubles each time, up to
    MAX_BACKOFF_SECONDS."""
    return float(min(MAX_BACKOFF_SECONDS, poll_seconds * 2 ** min(failures, 16)))


def describe(error: BaseException) -> dict[str, object]:
    """The error's type, its SQLSTATE and constraint if it has them, and the last frames: never
    its message, which might quote the file or a value."""
    frames = traceback.extract_tb(error.__traceback__)[-3:]
    described: dict[str, object] = {
        "error": type(error).__name__,
        "where": [f"{Path(frame.filename).name}:{frame.lineno} {frame.name}" for frame in frames],
    }
    for attribute in ("sqlstate", "constraint_name"):
        value = getattr(error, attribute, None)
        if isinstance(value, str):
            described[attribute] = value
    return described


async def _wait(stop: asyncio.Event, seconds: float) -> None:
    with contextlib.suppress(TimeoutError):
        await asyncio.wait_for(stop.wait(), seconds)
