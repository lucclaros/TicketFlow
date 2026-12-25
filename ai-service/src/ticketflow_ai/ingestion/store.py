"""The worker's database access, as the AI role (AD-03): it claims jobs, reads documents and their
files, and writes chunks and outcomes. The role can do nothing else.

A claim sets the job's StartedAt and adds one to its Attempts, and the two identify it. Each write
first checks that the job is still Running under the same claim, so a worker whose job was claimed
again, after the timeout, stores nothing. It locks the document before the job: the API's delete
goes from the document to its jobs, so the two never wait for each other in a circle. Giving up on
stuck jobs keeps that order too (R-008-1).

A job that fails fails its document too, unless the document is Ready: a failed reindex leaves a
ready document, and its chunks, as they were."""

import math
from collections.abc import Sequence
from dataclasses import dataclass
from datetime import datetime
from enum import StrEnum
from typing import Any
from uuid import UUID

import asyncpg

from .chunking import Chunk

DATABASE_ERRORS: tuple[type[Exception], ...] = (
    OSError,
    asyncpg.PostgresError,
    asyncpg.InterfaceError,
)
"""What the worker waits out: the database is down, unreachable or refused the work."""

REFUSED_ERRORS: tuple[type[Exception], ...] = (
    asyncpg.DataError,
    asyncpg.IntegrityConstraintViolationError,
)
"""The database refused one job's data. That job fails, and the worker goes on."""


class JobKind(StrEnum):
    INGEST = "Ingest"
    REINDEX = "Reindex"


class Finish(StrEnum):
    STORED = "stored"
    LOST = "lost"
    """The job was claimed again, or deleted together with its document."""
    DUPLICATE = "duplicate"
    """Another document got the same text first."""


@dataclass(frozen=True, slots=True)
class ClaimedJob:
    id: UUID
    document_id: UUID
    kind: JobKind
    attempt: int
    """The job's Attempts after this claim."""
    started_at: datetime
    created_at: datetime
    """When the job was queued, by the API's clock. started_at is by the database's."""


@dataclass(frozen=True, slots=True)
class Document:
    id: UUID
    title: str
    content_type: str
    content: bytes | None
    """None when the document has no file."""


_LOCK_STUCK_DOCUMENTS = """
SELECT d."Id" FROM ai."KbDocuments" AS d
WHERE d."Id" IN (
    SELECT "DocumentId" FROM ai."IngestionJobs"
    WHERE "Status" = 'Running'
        AND "StartedAt" < now() - make_interval(secs => $1)
        AND "Attempts" >= $2
)
ORDER BY d."Id"
FOR NO KEY UPDATE SKIP LOCKED
"""

# Only the jobs of the documents locked first. now() is the transaction's start in both statements.
_GIVE_UP = """
WITH abandoned AS (
    UPDATE ai."IngestionJobs"
    SET "Status" = 'Failed', "FinishedAt" = GREATEST(now(), "StartedAt"), "Error" = $3
    WHERE "DocumentId" = ANY($4::uuid[])
        AND "Status" = 'Running'
        AND "StartedAt" < now() - make_interval(secs => $1)
        AND "Attempts" >= $2
    RETURNING "DocumentId"
),
documents AS (
    UPDATE ai."KbDocuments" AS d
    SET "Status" = 'Failed', "Error" = $3
    FROM abandoned AS a
    WHERE d."Id" = a."DocumentId" AND d."Status" <> 'Ready'
    RETURNING d."Id"
)
SELECT count(*) FROM abandoned
"""

_CLAIM = """
WITH next AS (
    SELECT "Id" FROM ai."IngestionJobs"
    WHERE "Status" = 'Queued'
        OR ("Status" = 'Running'
            AND "StartedAt" < now() - make_interval(secs => $1)
            AND "Attempts" < $2)
    -- Jobs never started first, in the order they came. A job put back in the queue goes after
    -- them, so one that keeps failing does not hold up the others.
    ORDER BY "StartedAt" NULLS FIRST, "CreatedAt", "Id"
    LIMIT 1
    FOR UPDATE SKIP LOCKED
)
UPDATE ai."IngestionJobs" AS j
SET "Status" = 'Running', "Attempts" = j."Attempts" + 1, "StartedAt" = now(), "Error" = NULL
FROM next
WHERE j."Id" = next."Id"
RETURNING j."Id", j."DocumentId", j."Kind", j."Attempts", j."StartedAt", j."CreatedAt"
"""

_DOCUMENT = """
SELECT d."Id", d."Title", d."ContentType", f."Content"
FROM ai."KbDocuments" AS d LEFT JOIN ai."KbDocumentFiles" AS f ON f."DocumentId" = d."Id"
WHERE d."Id" = $1
"""

_SAME_TEXT = """
SELECT "Title" FROM ai."KbDocuments" WHERE "NormalizedHash" = $1 AND "Id" <> $2
"""

_LOCK_DOCUMENT = 'SELECT 1 FROM ai."KbDocuments" WHERE "Id" = $1 FOR NO KEY UPDATE'

_LOCK_JOB = """
SELECT 1 FROM ai."IngestionJobs"
WHERE "Id" = $1 AND "Status" = 'Running' AND "Attempts" = $2 AND "StartedAt" = $3
FOR UPDATE
"""

_INSERT_CHUNK = """
INSERT INTO ai."KbChunks"
    ("DocumentId", "Ordinal", "Text", "Heading", "Page", "StartOffset", "EndOffset", "Embedding",
     "Model")
VALUES ($1, $2, $3, $4, $5, $6, $7, $8::text::vector, $9)
"""


def vector_literal(vector: Sequence[float]) -> str:
    """pgvector's text form. A value too small for a 4-byte float becomes 0, which pgvector would
    otherwise refuse as out of range."""
    if not all(math.isfinite(value) for value in vector):
        raise ValueError("A vector holds a value that is not a finite number.")
    values = (0.0 if abs(value) < 1e-37 else value for value in vector)
    return "[" + ",".join(format(value, ".9g") for value in values) + "]"


class JobStore:
    def __init__(self, pool: Any, *, timeout_seconds: int, max_attempts: int) -> None:
        self._pool = pool
        self._timeout = float(timeout_seconds)
        self._max_attempts = max_attempts

    async def give_up_on_stuck_jobs(self, reason: str) -> int:
        """Fails the jobs that ran past the timeout on their last attempt, and their documents.

        The documents are locked first, as in every other write. One that is locked already is
        skipped, without waiting: a worker is storing its job, or the API is deleting it, and the
        next poll looks again."""
        async with self._pool.acquire() as connection, connection.transaction():
            rows = await connection.fetch(_LOCK_STUCK_DOCUMENTS, self._timeout, self._max_attempts)
            if not rows:
                return 0
            documents = [row[0] for row in rows]
            count = await connection.fetchval(
                _GIVE_UP, self._timeout, self._max_attempts, reason, documents
            )
        return int(count)

    async def claim(self) -> ClaimedJob | None:
        """The oldest queued job, or a running one past the timeout with attempts left."""
        row = await self._pool.fetchrow(_CLAIM, self._timeout, self._max_attempts)
        if row is None:
            return None
        return ClaimedJob(row[0], row[1], JobKind(row[2]), int(row[3]), row[4], row[5])

    async def document(self, document_id: UUID) -> Document | None:
        row = await self._pool.fetchrow(_DOCUMENT, document_id)
        if row is None:
            return None
        content = None if row[3] is None else bytes(row[3])
        return Document(row[0], str(row[1]), str(row[2]), content)

    async def title_with_same_text(self, document_id: UUID, normalized_hash: bytes) -> str | None:
        title = await self._pool.fetchval(_SAME_TEXT, normalized_hash, document_id)
        return None if title is None else str(title)

    async def finish(
        self,
        job: ClaimedJob,
        normalized_hash: bytes,
        chunks: Sequence[Chunk],
        vectors: Sequence[Sequence[float]],
        model: str,
    ) -> Finish:
        """Replaces the document's chunks, and marks it Ready and the job Succeeded, at once."""
        if len(chunks) != len(vectors):
            raise ValueError("Every chunk needs one vector.")
        rows = [
            (
                job.document_id,
                ordinal,
                piece.text,
                piece.heading,
                piece.page,
                piece.start,
                piece.end,
                vector_literal(vector),
                model,
            )
            for ordinal, (piece, vector) in enumerate(zip(chunks, vectors, strict=True))
        ]
        async with self._pool.acquire() as connection, connection.transaction():
            if not await self._lock(connection, job):
                return Finish.LOST
            try:
                async with connection.transaction():
                    await connection.execute(
                        """
                        UPDATE ai."KbDocuments"
                        SET "NormalizedHash" = $2, "Status" = 'Ready', "Error" = NULL
                        WHERE "Id" = $1
                        """,
                        job.document_id,
                        normalized_hash,
                    )
            except asyncpg.UniqueViolationError:
                # Another document has the same text: the unique index decides between two jobs
                # that ran at once (R-006-3).
                return Finish.DUPLICATE
            await connection.execute(
                'DELETE FROM ai."KbChunks" WHERE "DocumentId" = $1', job.document_id
            )
            await connection.executemany(_INSERT_CHUNK, rows)
            await connection.execute(
                """
                UPDATE ai."IngestionJobs"
                SET "Status" = 'Succeeded', "FinishedAt" = GREATEST(now(), "StartedAt")
                WHERE "Id" = $1
                """,
                job.id,
            )
        return Finish.STORED

    async def fail(self, job: ClaimedJob, reason: str) -> bool:
        """Fails the job, and its document unless it is Ready. False if the claim was lost."""
        async with self._pool.acquire() as connection, connection.transaction():
            if not await self._lock(connection, job):
                return False
            await connection.execute(
                """
                UPDATE ai."IngestionJobs"
                SET "Status" = 'Failed', "FinishedAt" = GREATEST(now(), "StartedAt"), "Error" = $2
                WHERE "Id" = $1
                """,
                job.id,
                reason,
            )
            await connection.execute(
                """
                UPDATE ai."KbDocuments" SET "Status" = 'Failed', "Error" = $2
                WHERE "Id" = $1 AND "Status" <> 'Ready'
                """,
                job.document_id,
                reason,
            )
        return True

    async def requeue(self, job: ClaimedJob, reason: str) -> bool:
        """Puts the job back in the queue, and gives its attempt back: the reason was not the
        document's. False if the claim was lost."""
        async with self._pool.acquire() as connection, connection.transaction():
            if not await self._lock(connection, job):
                return False
            await connection.execute(
                """
                UPDATE ai."IngestionJobs"
                SET "Status" = 'Queued', "Attempts" = "Attempts" - 1, "Error" = $2
                WHERE "Id" = $1
                """,
                job.id,
                reason,
            )
        return True

    @staticmethod
    async def _lock(connection: Any, job: ClaimedJob) -> bool:
        await connection.execute(_LOCK_DOCUMENT, job.document_id)
        found = await connection.fetchval(_LOCK_JOB, job.id, job.attempt, job.started_at)
        return found is not None
