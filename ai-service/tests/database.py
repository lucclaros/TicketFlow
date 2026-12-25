"""PostgreSQL for the integration tests: the migrated test database, as its owner and as the AI test
role (AD-03). To run them, set two URLs, and keep the passwords in PostgreSQL's password file
(pgpass.conf on Windows, .pgpass elsewhere):

    TICKETFLOW_TEST_DATABASE_URL=postgresql://ticketflow_test@localhost:5432/ticketflow_test
    TICKETFLOW_TEST_AI_DATABASE_URL=postgresql://ticketflow_ai_test@localhost:5432/ticketflow_test
    uv run pytest -m integration

Without them the tests are skipped, unless TICKETFLOW_TEST_DATABASE_REQUIRED is 1, as in CI: there
they fail. The owner creates each test's documents and deletes them afterwards; the worker connects
as the AI role, so the tests also show that its privileges are enough."""

import os
from collections.abc import Awaitable, Callable
from dataclasses import dataclass, field
from typing import Any
from uuid import UUID, uuid4

import asyncpg
import pytest

from ticketflow_ai.ingestion.loop import run_with_database
from ticketflow_ai.ingestion.store import JobStore

TITLE_PREFIX = "pytest: "
"""Every document these tests create has a title that starts with it."""


def urls() -> tuple[str, str]:
    owner = os.environ.get("TICKETFLOW_TEST_DATABASE_URL", "")
    ai = os.environ.get("TICKETFLOW_TEST_AI_DATABASE_URL", "")
    if owner and ai:
        return owner, ai
    reason = "TICKETFLOW_TEST_DATABASE_URL and TICKETFLOW_TEST_AI_DATABASE_URL are not set"
    if os.environ.get("TICKETFLOW_TEST_DATABASE_REQUIRED") == "1":
        pytest.fail(reason)
    pytest.skip(reason)


@dataclass
class Database:
    owner: Any
    """A pool as the database's owner, for the test's own rows."""
    ai: Any
    """A pool as the AI test role: what the worker uses."""
    documents: list[UUID] = field(default_factory=list)

    async def add_document(
        self,
        content: bytes,
        *,
        title: str = "Password resets",
        content_type: str = "text/markdown",
        status: str = "Pending",
    ) -> UUID:
        document_id = uuid4()
        async with self.owner.acquire() as connection, connection.transaction():
            await connection.execute(
                """
                INSERT INTO ai."KbDocuments" ("Id", "Title", "Audience", "FileName", "ContentType",
                    "SizeBytes", "FileHash", "Status", "CreatedAt")
                VALUES ($1, $2, 'Staff', 'document', $3, $4, $5, $6, now())
                """,
                document_id,
                TITLE_PREFIX + title,
                content_type,
                len(content),
                os.urandom(32),
                status,
            )
            await connection.execute(
                'INSERT INTO ai."KbDocumentFiles" ("DocumentId", "Content") VALUES ($1, $2)',
                document_id,
                content,
            )
        self.documents.append(document_id)
        return document_id

    async def add_job(
        self,
        document_id: UUID,
        *,
        kind: str = "Ingest",
        status: str = "Queued",
        attempts: int = 0,
        started_seconds_ago: float | None = None,
        queued_seconds_ago: float = 0.0,
    ) -> UUID:
        job_id = uuid4()
        await self.owner.execute(
            """
            INSERT INTO ai."IngestionJobs"
                ("Id", "DocumentId", "Kind", "Status", "Attempts", "StartedAt", "CreatedAt")
            VALUES ($1, $2, $3, $4, $5, now() - make_interval(secs => $6::float8),
                now() - make_interval(secs => $7::float8))
            """,
            job_id,
            document_id,
            kind,
            status,
            attempts,
            started_seconds_ago,
            queued_seconds_ago,
        )
        return job_id

    async def job(self, job_id: UUID) -> Any:
        return await self.owner.fetchrow(
            """
            SELECT "Status", "Attempts", "Error", "StartedAt", "FinishedAt"
            FROM ai."IngestionJobs" WHERE "Id" = $1
            """,
            job_id,
        )

    async def document(self, document_id: UUID) -> Any:
        return await self.owner.fetchrow(
            'SELECT "Status", "Error", "NormalizedHash" FROM ai."KbDocuments" WHERE "Id" = $1',
            document_id,
        )

    async def chunks(self, document_id: UUID) -> list[Any]:
        rows: list[Any] = await self.owner.fetch(
            """
            SELECT "Ordinal", "Text", "Heading", "Page", "StartOffset", "EndOffset", "Model"
            FROM ai."KbChunks" WHERE "DocumentId" = $1 ORDER BY "Ordinal"
            """,
            document_id,
        )
        return rows

    async def delete_document(self, document_id: UUID) -> None:
        # Its file, chunks and jobs go with it.
        await self.owner.execute('DELETE FROM ai."KbDocuments" WHERE "Id" = $1', document_id)

    def store(self, *, timeout_seconds: int = 900, max_attempts: int = 3) -> JobStore:
        return JobStore(self.ai, timeout_seconds=timeout_seconds, max_attempts=max_attempts)


def require_test_database(name: str) -> None:
    """As in the API's tests. Elsewhere the worker would claim real jobs, and these tests delete
    rows."""
    if not name.endswith("_test"):
        pytest.fail(f"The test database's name must end with _test, not {name!r}.")


def with_database(scenario: Callable[[Database], Awaitable[None]]) -> None:
    """Runs the scenario with an empty queue, and deletes its documents afterwards."""
    owner_url, ai_url = urls()

    async def run() -> None:
        owner = await asyncpg.create_pool(owner_url, min_size=1, max_size=4)
        ai = await asyncpg.create_pool(ai_url, min_size=1, max_size=4)
        database = Database(owner, ai)
        try:
            for pool in (owner, ai):
                require_test_database(str(await pool.fetchval("SELECT current_database()")))
            # What an interrupted run of these tests left behind, and nothing else.
            await owner.execute(
                'DELETE FROM ai."KbDocuments" WHERE starts_with("Title", $1)', TITLE_PREFIX
            )
            # The worker claims any open job: one of another test's would make these tests wrong.
            open_jobs = await owner.fetchval(
                """
                SELECT count(*) FROM ai."IngestionJobs" WHERE "Status" IN ('Queued', 'Running')
                """
            )
            assert open_jobs == 0, f"The test database holds {open_jobs} open ingestion jobs."
            await scenario(database)
        finally:
            for document_id in database.documents:
                await database.delete_document(document_id)
            await ai.close()
            await owner.close()

    run_with_database(run())
