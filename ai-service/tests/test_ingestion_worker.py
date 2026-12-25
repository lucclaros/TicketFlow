"""The worker's decisions, against a queue in memory. The SQL behind them is tested against
PostgreSQL in test_ingestion_database.py."""

import asyncio
import io
from collections.abc import Sequence
from dataclasses import dataclass, field
from datetime import UTC, datetime, timedelta
from typing import Any
from uuid import UUID, uuid4

import asyncpg
import pytest

from ticketflow_ai.ingestion.chunking import Chunk, chunk
from ticketflow_ai.ingestion.extract import extract
from ticketflow_ai.ingestion.store import ClaimedJob, Document, Finish, JobKind
from ticketflow_ai.ingestion.text import text_hash
from ticketflow_ai.ingestion.worker import (
    GAVE_UP_ON_MODEL,
    MAX_BACKOFF_SECONDS,
    MODEL_FAILED,
    MODEL_UNREACHABLE,
    NO_FILE,
    REFUSED,
    UNEXPECTED,
    Step,
    Worker,
    backoff,
    duplicate_reason,
)
from ticketflow_ai.llm.errors import (
    ModelError,
    ModelOutputError,
    ModelRejectedError,
    ModelTimeoutError,
    ModelUnavailableError,
)

from .ingestion_support import Embedder, read_here
from .pdfs import make_pdf
from .support import log_entries

SECRET_SENTENCE = "The vault code is 4417."
TEXT = f"# Reset a password\n\nOpen the portal. {SECRET_SENTENCE}\n\n# Unlock\n\nCall the desk."


@dataclass
class Queue:
    """JobStore's behavior, in memory, with a record of what the worker asked of it."""

    jobs: list[ClaimedJob] = field(default_factory=list)
    documents: dict[UUID, Document] = field(default_factory=dict)
    same_titles: list[str | None] = field(default_factory=lambda: [None])
    """What the duplicate lookups answer, in order; the last one repeats."""
    outcome: Finish = Finish.STORED
    owned: bool = True
    """Whether fail and requeue still find the claim the worker's."""
    stuck: int = 0
    claim_errors: list[Exception] = field(default_factory=list)
    finish_error: Exception | None = None
    stop: asyncio.Event | None = None
    stop_after_claims: int = 0
    claims: int = 0
    failed: list[tuple[UUID, str]] = field(default_factory=list)
    requeued: list[tuple[UUID, str]] = field(default_factory=list)
    stored: list[tuple[UUID, bytes, int, str]] = field(default_factory=list)

    async def give_up_on_stuck_jobs(self, reason: str) -> int:
        stuck, self.stuck = self.stuck, 0
        return stuck

    async def claim(self) -> ClaimedJob | None:
        self.claims += 1
        if self.stop is not None and self.claims >= self.stop_after_claims:
            self.stop.set()
        if self.claim_errors:
            raise self.claim_errors.pop(0)
        return self.jobs.pop(0) if self.jobs else None

    async def document(self, document_id: UUID) -> Document | None:
        return self.documents.get(document_id)

    async def title_with_same_text(self, document_id: UUID, normalized_hash: bytes) -> str | None:
        return self.same_titles.pop(0) if len(self.same_titles) > 1 else self.same_titles[0]

    async def finish(
        self,
        job: ClaimedJob,
        normalized_hash: bytes,
        chunks: Sequence[Chunk],
        vectors: Sequence[Sequence[float]],
        model: str,
    ) -> Finish:
        if self.finish_error is not None:
            raise self.finish_error
        assert len(chunks) == len(vectors)
        if self.outcome is Finish.STORED:
            self.stored.append((job.id, normalized_hash, len(chunks), model))
        return self.outcome

    async def fail(self, job: ClaimedJob, reason: str) -> bool:
        if self.owned:
            self.failed.append((job.id, reason))
        return self.owned

    async def requeue(self, job: ClaimedJob, reason: str) -> bool:
        if self.owned:
            self.requeued.append((job.id, reason))
        return self.owned


MODEL_WAIT_SECONDS = 3600.0


def queue_with(
    content: bytes | None = TEXT.encode(),
    content_type: str = "text/markdown",
    *,
    queued_seconds_before: float = 0.0,
    **values: Any,
) -> tuple[Queue, ClaimedJob]:
    """A queue with one claimed job, queued `queued_seconds_before` its claim."""
    document = Document(uuid4(), "Password resets", content_type, content)
    started = datetime.now(UTC)
    queued = started - timedelta(seconds=queued_seconds_before)
    job = ClaimedJob(uuid4(), document.id, JobKind.INGEST, 1, started, queued)
    return Queue(jobs=[job], documents={document.id: document}, **values), job


def make_worker(queue: Queue, embedder: Embedder | None = None, **options: Any) -> Worker:
    return Worker(
        queue,
        embedder or Embedder(),
        poll_seconds=0.01,
        model_wait_seconds=MODEL_WAIT_SECONDS,
        **options,
    )


def run_once(queue: Queue, embedder: Embedder | None = None) -> Step:
    return asyncio.run(make_worker(queue, embedder, read=read_here).run_once())


def no_line_quotes_the_file(output: io.StringIO) -> bool:
    return all(SECRET_SENTENCE not in line for line in output.getvalue().splitlines())


def entries(output: io.StringIO, message: str) -> list[dict[str, Any]]:
    return [entry for entry in log_entries(output) if entry["message"] == message]


def test_a_document_is_chunked_embedded_and_stored(log_output: io.StringIO) -> None:
    queue, job = queue_with()

    assert run_once(queue) is Step.DONE

    expected_hash = text_hash(chunk(extract(TEXT.encode(), "text/markdown")).text)
    assert queue.stored == [(job.id, expected_hash, 2, "fake-hashing")]
    assert queue.failed == []
    succeeded = entries(log_output, "Ingestion job succeeded")
    assert [(e["jobId"], e["chunks"], e["model"]) for e in succeeded] == [
        (str(job.id), 2, "fake-hashing")
    ]
    assert no_line_quotes_the_file(log_output)


def test_the_chunks_are_embedded_in_batches_of_sixteen() -> None:
    sections = "\n\n".join(f"# Section {number}\n\nText {number}." for number in range(40))
    queue, _ = queue_with(sections.encode())
    embedder = Embedder()

    run_once(queue, embedder)

    assert embedder.batches == [16, 16, 8]
    assert queue.stored[0][2] == 40


def test_the_default_reader_reads_in_a_child_process() -> None:
    queue, job = queue_with()
    worker = make_worker(queue)

    assert asyncio.run(worker.run_once()) is Step.DONE
    assert [(stored[0], stored[2]) for stored in queue.stored] == [(job.id, 2)]


def test_a_pdf_whose_character_map_gives_a_lone_surrogate_is_stored() -> None:
    # It failed as unexpected: its text could not be hashed (R-008-2).
    queue, job = queue_with(make_pdf(["ABBA"], to_unicode={"A": "D800"}), "application/pdf")

    assert run_once(queue) is Step.DONE

    assert queue.failed == []
    assert [stored[0] for stored in queue.stored] == [job.id]


def test_a_document_without_a_file_fails() -> None:
    queue, job = queue_with(content=None)
    embedder = Embedder()

    run_once(queue, embedder)

    assert queue.failed == [(job.id, NO_FILE)]
    assert embedder.batches == []


def test_a_file_that_cannot_be_read_fails_with_the_readers_reason() -> None:
    queue, job = queue_with(b"<html></html>", "text/html")

    run_once(queue)

    assert len(queue.failed) == 1
    assert queue.failed[0][0] == job.id
    assert queue.failed[0][1].startswith("The file's type is not supported")


def test_a_text_another_document_has_fails_before_any_embedding() -> None:
    queue, job = queue_with(same_titles=["Account help"])
    embedder = Embedder()

    run_once(queue, embedder)

    reason = 'The text is the same as that of the document "Account help".'
    assert queue.failed == [(job.id, reason)]
    assert embedder.batches == []
    assert queue.stored == []


def test_a_duplicate_stored_meanwhile_by_another_job_fails_this_one() -> None:
    # The first lookup finds nothing; the unique index then refuses the text, which the other job
    # stored while this one was embedding (R-006-3).
    queue, job = queue_with(same_titles=[None, "Account help"], outcome=Finish.DUPLICATE)

    assert run_once(queue) is Step.DONE

    assert queue.failed == [(job.id, duplicate_reason("Account help"))]
    assert queue.stored == []


def test_a_job_taken_over_while_it_ran_stores_and_fails_nothing(log_output: io.StringIO) -> None:
    queue, _ = queue_with(outcome=Finish.LOST)

    assert run_once(queue) is Step.DONE

    assert (queue.stored, queue.failed) == ([], [])
    assert "Ingestion job taken over or deleted: result dropped" in {
        entry["message"] for entry in log_entries(log_output)
    }


@pytest.mark.parametrize("error_type", [ModelUnavailableError, ModelTimeoutError])
def test_a_model_that_cannot_be_reached_puts_the_job_back(error_type: type[ModelError]) -> None:
    queue, job = queue_with(queued_seconds_before=MODEL_WAIT_SECONDS - 1)

    step = run_once(queue, Embedder(error_type("down", provider="fake", model="fake-hashing")))

    assert step is Step.WAIT
    assert queue.requeued == [(job.id, MODEL_UNREACHABLE)]
    assert queue.failed == []


@pytest.mark.parametrize("error_type", [ModelUnavailableError, ModelTimeoutError])
def test_a_job_that_waited_too_long_for_the_model_fails(error_type: type[ModelError]) -> None:
    queue, job = queue_with(queued_seconds_before=MODEL_WAIT_SECONDS)

    step = run_once(queue, Embedder(error_type("down", provider="fake", model="fake-hashing")))

    assert step is Step.DONE
    assert (queue.requeued, queue.failed) == ([], [(job.id, GAVE_UP_ON_MODEL)])


def test_a_job_queued_long_ago_still_succeeds_when_the_model_answers() -> None:
    queue, job = queue_with(queued_seconds_before=10 * MODEL_WAIT_SECONDS)

    assert run_once(queue) is Step.DONE
    assert ([stored[0] for stored in queue.stored], queue.failed) == ([job.id], [])


def test_a_job_taken_over_is_not_put_back() -> None:
    queue, _ = queue_with(owned=False)

    step = run_once(queue, Embedder(ModelUnavailableError("down", provider="f", model="m")))

    assert step is Step.DONE
    assert (queue.requeued, queue.failed) == ([], [])


@pytest.mark.parametrize("error_type", [ModelRejectedError, ModelOutputError])
def test_a_model_that_refuses_the_text_fails_the_job(error_type: type[ModelError]) -> None:
    queue, job = queue_with()

    run_once(queue, Embedder(error_type("no", provider="fake", model="fake-hashing")))

    assert queue.failed == [(job.id, MODEL_FAILED)]
    assert queue.requeued == []


def test_a_document_deleted_after_the_claim_is_left_alone() -> None:
    queue, _ = queue_with()
    queue.documents.clear()
    embedder = Embedder()

    assert run_once(queue, embedder) is Step.DONE
    assert (queue.failed, queue.stored, embedder.batches) == ([], [], [])


def test_data_the_database_refuses_fails_the_job_and_the_log_names_only_the_constraint(
    log_output: io.StringIO,
) -> None:
    refused = asyncpg.CheckViolationError(f"failing row contains ({SECRET_SENTENCE})")
    refused.constraint_name = "CK_KbChunks_Text"
    queue, job = queue_with(finish_error=refused)

    assert run_once(queue) is Step.DONE

    assert queue.failed == [(job.id, REFUSED)]
    [entry] = entries(log_output, "Ingestion job's data refused")
    assert (entry["error"], entry["sqlstate"], entry["constraint_name"]) == (
        "CheckViolationError",
        "23514",
        "CK_KbChunks_Text",
    )
    assert no_line_quotes_the_file(log_output)


def test_an_unexpected_error_fails_the_job_and_the_log_omits_its_message(
    log_output: io.StringIO,
) -> None:
    queue, job = queue_with()

    run_once(queue, Embedder(RuntimeError(SECRET_SENTENCE)))

    assert queue.failed == [(job.id, UNEXPECTED)]
    [entry] = entries(log_output, "Ingestion job hit an unexpected error")
    assert entry["error"] == "RuntimeError"
    assert entry["where"]
    assert no_line_quotes_the_file(log_output)


def test_a_database_that_cannot_be_used_is_waited_out(log_output: io.StringIO) -> None:
    async def scenario() -> None:
        stop = asyncio.Event()
        queue = Queue(claim_errors=[ConnectionRefusedError()], stop=stop, stop_after_claims=2)
        await asyncio.wait_for(make_worker(queue).run(stop), 10)

    asyncio.run(scenario())

    [entry] = entries(log_output, "The worker could not use the database")
    assert (entry["error"], entry["retryInSeconds"]) == ("ConnectionRefusedError", 0.02)


def test_the_model_is_unloaded_once_the_queue_is_empty_again() -> None:
    unloads = 0

    async def scenario() -> Queue:
        stop = asyncio.Event()
        queue, _ = queue_with()

        async def unload() -> None:
            nonlocal unloads
            unloads += 1
            stop.set()

        worker = make_worker(queue, read=read_here, idle=unload)
        await asyncio.wait_for(worker.run(stop), 10)
        return queue

    queue = asyncio.run(scenario())

    assert unloads == 1
    assert len(queue.stored) == 1


def test_an_unload_that_fails_is_logged_and_the_worker_goes_on(log_output: io.StringIO) -> None:
    async def scenario() -> None:
        stop = asyncio.Event()
        queue, _ = queue_with()

        async def unload() -> None:
            stop.set()
            raise ModelUnavailableError("down", provider="ollama", model="nomic-embed-text")

        worker = make_worker(queue, read=read_here, idle=unload)
        await asyncio.wait_for(worker.run(stop), 10)

    asyncio.run(scenario())

    assert "The model could not be unloaded" in {e["message"] for e in log_entries(log_output)}


def test_jobs_given_up_are_logged(log_output: io.StringIO) -> None:
    queue = Queue(stuck=2)

    assert run_once(queue) is Step.IDLE

    [entry] = entries(log_output, "Ingestion jobs abandoned")
    assert entry["jobs"] == 2


def test_the_backoff_doubles_up_to_its_maximum() -> None:
    assert [backoff(5, failures) for failures in (1, 2, 3)] == [10, 20, 40]
    assert backoff(5, 7) == MAX_BACKOFF_SECONDS
    assert backoff(5, 100_000) == MAX_BACKOFF_SECONDS
