"""The worker against PostgreSQL, as the AI test role (P2.2, R-006-3). tests/database.py says how to
run these tests."""

import asyncio

import pytest

from ticketflow_ai.ingestion.chunking import chunk
from ticketflow_ai.ingestion.extract import extract
from ticketflow_ai.ingestion.store import Finish, vector_literal
from ticketflow_ai.ingestion.text import text_hash
from ticketflow_ai.ingestion.worker import (
    ABANDONED,
    GAVE_UP_ON_MODEL,
    MODEL_FAILED,
    MODEL_UNREACHABLE,
    Step,
    Worker,
    duplicate_reason,
)
from ticketflow_ai.llm.errors import ModelRejectedError, ModelUnavailableError
from ticketflow_ai.llm.fake import HashingEmbedder

from .database import TITLE_PREFIX, Database, with_database
from .ingestion_support import Embedder, read_here

pytestmark = pytest.mark.integration

GUIDE = (
    "# Reset a password\n\nOpen the self-service portal and choose Forgot password. The reset "
    "link expires after one hour.\n\n# Unlock an account\n\nAn account locks after five failed "
    "sign-ins. It unlocks by itself after fifteen minutes.\n\n# Printers\n\nThe third-floor "
    "printer needs a badge to release a job."
)
HOUR = 3600.0


MODEL_WAIT_SECONDS = 3600.0


def worker(database: Database, embedder: Embedder | None = None, **store: int) -> Worker:
    return Worker(
        database.store(**store),
        embedder or Embedder(),
        poll_seconds=0.01,
        model_wait_seconds=MODEL_WAIT_SECONDS,
        read=read_here,
    )


def test_a_document_is_ingested_and_its_chunks_are_found_by_similarity() -> None:
    async def scenario(database: Database) -> None:
        document = await database.add_document(GUIDE.encode())
        job = await database.add_job(document)

        # The file is read in a child process here, as in production.
        in_child = Worker(
            database.store(), Embedder(), poll_seconds=0.01, model_wait_seconds=MODEL_WAIT_SECONDS
        )
        assert await in_child.run_once() is Step.DONE

        ran = await database.job(job)
        assert (ran["Status"], ran["Attempts"], ran["Error"]) == ("Succeeded", 1, None)
        assert ran["FinishedAt"] >= ran["StartedAt"]
        expected = chunk(extract(GUIDE.encode(), "text/markdown"))
        stored = await database.document(document)
        assert (stored["Status"], stored["Error"]) == ("Ready", None)
        assert bytes(stored["NormalizedHash"]) == text_hash(expected.text)
        rows = await database.chunks(document)
        assert [
            (row["Ordinal"], row["Heading"], row["Text"], row["StartOffset"], row["EndOffset"])
            for row in rows
        ] == [
            (ordinal, piece.heading, piece.text, piece.start, piece.end)
            for ordinal, piece in enumerate(expected.chunks)
        ]
        assert {row["Model"] for row in rows} == {"fake-hashing"}

        # As the AI role, the chunk nearest to a question is the one that answers it.
        query = await HashingEmbedder().embed_query("How do I reset my password?", purpose="test")
        nearest = await database.ai.fetchval(
            """
            SELECT "Heading" FROM ai."KbChunks" WHERE "DocumentId" = $1
            ORDER BY "Embedding" <=> $2::text::vector LIMIT 1
            """,
            document,
            vector_literal(query.vectors[0]),
        )
        assert nearest == "Reset a password"

    with_database(scenario)


def test_a_reindex_replaces_the_chunks_and_a_failed_one_leaves_them() -> None:
    async def scenario(database: Database) -> None:
        document = await database.add_document(GUIDE.encode())
        await database.add_job(document)
        await worker(database).run_once()

        reindex = await database.add_job(document, kind="Reindex")
        await worker(database, Embedder(model="fake-other")).run_once()
        assert (await database.job(reindex))["Status"] == "Succeeded"
        assert {row["Model"] for row in await database.chunks(document)} == {"fake-other"}

        # A ready document, and its chunks, stay as they were.
        failed = await database.add_job(document, kind="Reindex")
        refusing = Embedder(ModelRejectedError("no", provider="fake", model="fake-third"))
        await worker(database, refusing).run_once()
        assert ((await database.job(failed))["Status"], (await database.job(failed))["Error"]) == (
            "Failed",
            MODEL_FAILED,
        )
        assert ((await database.document(document))["Status"]) == "Ready"
        rows = await database.chunks(document)
        assert len(rows) == 3
        assert {row["Model"] for row in rows} == {"fake-other"}

    with_database(scenario)


def test_a_document_with_the_text_of_another_fails_and_names_it() -> None:
    async def scenario(database: Database) -> None:
        first = await database.add_document(GUIDE.encode(), title="Account help")
        await database.add_job(first)
        await worker(database).run_once()

        # Other bytes, the same text once normalized.
        copy = await database.add_document(GUIDE.replace("\n", "\r\n").encode())
        job = await database.add_job(copy)
        embedder = Embedder()
        await worker(database, embedder).run_once()

        reason = duplicate_reason(TITLE_PREFIX + "Account help")
        ran = await database.job(job)
        assert (ran["Status"], ran["Error"]) == ("Failed", reason)
        stored = await database.document(copy)
        assert (stored["Status"], stored["Error"], stored["NormalizedHash"]) == (
            "Failed",
            reason,
            None,
        )
        assert embedder.batches == []

    with_database(scenario)


def test_two_jobs_with_the_same_text_at_once_leave_one_document_ready() -> None:
    async def scenario(database: Database) -> None:
        documents = [
            await database.add_document(GUIDE.encode(), title=title) for title in ("One", "Two")
        ]
        for document in documents:
            await database.add_job(document)

        # Both pass the first duplicate check, then embed at the same time.
        embedded = 0
        both = asyncio.Event()

        async def wait_for_the_other() -> None:
            nonlocal embedded
            embedded += 1
            if embedded == 2:
                both.set()
            await asyncio.wait_for(both.wait(), 30)

        steps = await asyncio.gather(
            worker(database, Embedder(before=wait_for_the_other)).run_once(),
            worker(database, Embedder(before=wait_for_the_other)).run_once(),
        )

        assert list(steps) == [Step.DONE, Step.DONE]
        outcomes = sorted([(await database.document(d))["Status"] for d in documents])
        assert outcomes == ["Failed", "Ready"]
        for document in documents:
            if (await database.document(document))["Status"] == "Failed":
                assert (await database.chunks(document)) == []
                assert (await database.document(document))["Error"].startswith(
                    "The text is the same as that of the document"
                )

    with_database(scenario)


def test_a_document_deleted_while_its_job_runs_keeps_nothing() -> None:
    async def scenario(database: Database) -> None:
        document = await database.add_document(GUIDE.encode())
        await database.add_job(document)

        async def delete() -> None:
            await database.delete_document(document)

        assert await worker(database, Embedder(before=delete)).run_once() is Step.DONE
        assert await database.chunks(document) == []
        assert await database.document(document) is None

    with_database(scenario)


def test_a_job_left_running_is_claimed_again_until_its_last_attempt() -> None:
    async def scenario(database: Database) -> None:
        recent = await database.add_document(GUIDE.encode(), title="Recent")
        running = await database.add_job(
            recent, status="Running", attempts=1, started_seconds_ago=60
        )
        stuck = await database.add_document(b"# Stuck\n\nA worker stopped here.", title="Stuck")
        again = await database.add_job(
            stuck, status="Running", attempts=1, started_seconds_ago=HOUR
        )
        spent = await database.add_document(b"# Spent\n\nIt stopped three times.", title="Spent")
        last = await database.add_job(spent, status="Running", attempts=3, started_seconds_ago=HOUR)

        assert await worker(database).run_once() is Step.DONE
        assert await worker(database).run_once() is Step.IDLE

        # Within the timeout, a job is its worker's.
        kept = await database.job(running)
        assert (kept["Status"], kept["Attempts"]) == ("Running", 1)
        # Past it, with attempts left, it is claimed again.
        retried = await database.job(again)
        assert (retried["Status"], retried["Attempts"]) == ("Succeeded", 2)
        # On its last attempt, it fails, with its document.
        given_up = await database.job(last)
        assert (given_up["Status"], given_up["Attempts"], given_up["Error"]) == (
            "Failed",
            3,
            ABANDONED,
        )
        assert given_up["FinishedAt"] >= given_up["StartedAt"]
        assert ((await database.document(spent))["Status"]) == "Failed"
        assert ((await database.document(spent))["Error"]) == ABANDONED

    with_database(scenario)


def test_giving_up_skips_a_job_whose_document_is_locked() -> None:
    """A worker that stores its job, and the API's delete, hold the document's lock, then take the
    job's. Giving up waits for neither, so it never deadlocks with them (R-008-1)."""

    async def scenario(database: Database) -> None:
        locked = await database.add_document(b"# Locked\n\nIt stopped three times.", title="Locked")
        waiting = await database.add_job(
            locked, status="Running", attempts=3, started_seconds_ago=HOUR
        )
        free = await database.add_document(b"# Free\n\nIt stopped three times too.", title="Free")
        given_up = await database.add_job(
            free, status="Running", attempts=3, started_seconds_ago=HOUR
        )
        store = database.store()

        async with database.ai.acquire() as connection, connection.transaction():
            # As a worker storing its job does: the document first, then the job.
            await connection.execute(
                'SELECT 1 FROM ai."KbDocuments" WHERE "Id" = $1 FOR NO KEY UPDATE', locked
            )
            assert await asyncio.wait_for(store.give_up_on_stuck_jobs(ABANDONED), 5) == 1
            await connection.execute(
                'SELECT 1 FROM ai."IngestionJobs" WHERE "Id" = $1 FOR UPDATE', waiting
            )

        assert (await database.job(given_up))["Status"] == "Failed"
        assert (await database.document(free))["Status"] == "Failed"
        assert (await database.job(waiting))["Status"] == "Running"
        # The next poll gives up on the other one.
        assert await store.give_up_on_stuck_jobs(ABANDONED) == 1
        assert (await database.job(waiting))["Status"] == "Failed"
        assert (await database.document(locked))["Status"] == "Failed"

    with_database(scenario)


def test_a_worker_whose_job_was_claimed_again_stores_nothing() -> None:
    async def scenario(database: Database) -> None:
        document = await database.add_document(GUIDE.encode())
        job = await database.add_job(document)
        slow = database.store()
        claim = await slow.claim()
        assert claim is not None

        # The slow worker passes the timeout, and another one takes the job over.
        await database.owner.execute(
            """
            UPDATE ai."IngestionJobs" SET "StartedAt" = now() - interval '1 hour' WHERE "Id" = $1
            """,
            job,
        )
        assert await worker(database, Embedder(model="fake-new")).run_once() is Step.DONE

        chunked = await read_here(GUIDE.encode(), "text/markdown")
        texts = [piece.text for piece in chunked.chunks]
        vectors = (await HashingEmbedder().embed_documents(texts, purpose="test")).vectors
        outcome = await slow.finish(claim, text_hash(chunked.text), chunked.chunks, vectors, "old")
        assert outcome is Finish.LOST
        assert await slow.fail(claim, "Too late.") is False
        assert await slow.requeue(claim, "Too late.") is False

        ran = await database.job(job)
        assert (ran["Status"], ran["Attempts"], ran["Error"]) == ("Succeeded", 2, None)
        assert {row["Model"] for row in await database.chunks(document)} == {"fake-new"}

    with_database(scenario)


def test_a_file_that_cannot_be_read_fails_the_job_and_the_document() -> None:
    async def scenario(database: Database) -> None:
        document = await database.add_document(
            b"%PDF-1.4\nnot really a PDF", content_type="application/pdf"
        )
        job = await database.add_job(document)

        await worker(database).run_once()

        ran = await database.job(job)
        assert (ran["Status"], ran["Error"]) == ("Failed", "The PDF could not be read.")
        stored = await database.document(document)
        assert (stored["Status"], stored["Error"]) == ("Failed", "The PDF could not be read.")

    with_database(scenario)


def test_a_model_that_cannot_be_reached_puts_the_job_back_without_using_an_attempt() -> None:
    async def scenario(database: Database) -> None:
        document = await database.add_document(GUIDE.encode())
        job = await database.add_job(document)

        down = Embedder(ModelUnavailableError("down", provider="fake", model="fake-hashing"))
        assert await worker(database, down).run_once() is Step.WAIT

        waiting = await database.job(job)
        assert (waiting["Status"], waiting["Attempts"], waiting["Error"]) == (
            "Queued",
            0,
            MODEL_UNREACHABLE,
        )
        assert (waiting["StartedAt"] is not None, waiting["FinishedAt"]) == (True, None)
        assert (await database.document(document))["Status"] == "Pending"

        assert await worker(database).run_once() is Step.DONE
        ran = await database.job(job)
        assert (ran["Status"], ran["Attempts"], ran["Error"]) == ("Succeeded", 1, None)

    with_database(scenario)


def test_a_job_that_waited_too_long_for_the_model_fails_with_its_document() -> None:
    async def scenario(database: Database) -> None:
        document = await database.add_document(GUIDE.encode())
        job = await database.add_job(document, queued_seconds_ago=MODEL_WAIT_SECONDS + 60)

        down = Embedder(ModelUnavailableError("down", provider="fake", model="fake-hashing"))
        assert await worker(database, down).run_once() is Step.DONE

        failed = await database.job(job)
        assert (failed["Status"], failed["Attempts"], failed["Error"]) == (
            "Failed",
            1,
            GAVE_UP_ON_MODEL,
        )
        assert failed["FinishedAt"] is not None
        stored = await database.document(document)
        assert (stored["Status"], stored["Error"]) == ("Failed", GAVE_UP_ON_MODEL)
        assert await database.chunks(document) == []

    with_database(scenario)


def test_a_job_put_back_waits_behind_the_jobs_never_started() -> None:
    async def scenario(database: Database) -> None:
        first = await database.add_document(GUIDE.encode(), title="First")
        put_back = await database.add_job(first, started_seconds_ago=60)
        second = await database.add_document(b"# Second\n\nQueued after the first.", title="Second")
        fresh = await database.add_job(second)

        claimed = await database.store().claim()

        assert claimed is not None
        assert claimed.id == fresh
        await database.store().fail(claimed, "Done with it.")
        later = await database.store().claim()
        assert later is not None
        assert later.id == put_back

    with_database(scenario)
