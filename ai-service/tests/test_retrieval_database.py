"""Retrieval against PostgreSQL and pgvector, as the AI role (see database.py)."""

import asyncpg
import pytest

from ticketflow_ai.llm.fake import HashingEmbedder
from ticketflow_ai.retrieval import RetrievalError, Retriever

from .database import TITLE_PREFIX, Database, with_database
from .ingestion_support import Embedder
from .test_ingestion_database import worker

pytestmark = pytest.mark.integration


class ZeroEmbedder(HashingEmbedder):
    def vector(self, text: str) -> tuple[float, ...]:
        return (0.0,) * self.dimensions


def retriever(database: Database, *, model: str = "fake-hashing", least: float = 0.1) -> Retriever:
    return Retriever(database.ai, HashingEmbedder(model=model), min_similarity=least)


async def ingest(database: Database, title: str, text: str, model: str = "fake-hashing") -> None:
    document = await database.add_document(text.encode(), title=title)
    await database.add_job(document)
    await worker(database, Embedder(model=model)).run_once()


async def set_audience(database: Database, title: str, audience: str) -> None:
    await database.owner.execute(
        'UPDATE ai."KbDocuments" SET "Audience" = $2 WHERE "Title" = $1',
        TITLE_PREFIX + title,
        audience,
    )


async def titles(search: Retriever, query: str, *audiences: str, top_k: int = 8) -> list[str]:
    found = await search.search(query, audiences, top_k=top_k)  # type: ignore[arg-type]
    return [passage.title.removeprefix(TITLE_PREFIX) for passage in found]


def test_the_expected_chunk_ranks_first_and_unrelated_ones_are_left_out() -> None:
    async def scenario(database: Database) -> None:
        await ingest(database, "Printers", "# Jams\n\nOpen the printer door and pull the paper.")
        await ingest(database, "Passwords", "# Reset\n\nThe reset link expires after one hour.")
        search = retriever(database)

        found = await search.search("when does the reset link expire", ["Staff"], top_k=8)

        assert found[0].title == TITLE_PREFIX + "Passwords"
        assert found[0].heading == "Reset"
        assert "expires after one hour" in found[0].text
        assert 0 < found[0].similarity <= 1
        assert [p.similarity for p in found] == sorted((p.similarity for p in found), reverse=True)
        assert await search.search("zzz qqq xxx", ["Staff"], top_k=8) == []
        # The distance of a zero vector to everything is NaN.
        zero = Retriever(database.ai, ZeroEmbedder(), min_similarity=0.0)
        assert await zero.search("printer", ["Staff"], top_k=8) == []
        assert len(await search.search("the printer reset link", ["Staff"], top_k=1)) == 1

    with_database(scenario)


def test_documents_outside_the_audiences_never_appear() -> None:
    async def scenario(database: Database) -> None:
        await ingest(database, "Internal", "The escalation phone rings in the staff room.")
        await ingest(database, "Public", "The escalation phone is for urgent calls.")
        await set_audience(database, "Public", "Everyone")
        search = retriever(database, least=0.0)

        assert await titles(search, "escalation phone", "Everyone") == ["Public"]
        found = await search.search("escalation phone", ["Staff", "Everyone"], top_k=8)
        assert {p.title.removeprefix(TITLE_PREFIX): p.audience for p in found} == {
            "Internal": "Staff",
            "Public": "Everyone",
        }
        assert await titles(search, "escalation phone", "Staff") == ["Internal"]
        both = await titles(search, "escalation phone", "Staff", "Everyone")
        assert sorted(both) == ["Internal", "Public"]
        # Even when only one result fits, the filter comes first.
        exact = "The escalation phone rings in the staff room."
        assert await titles(search, exact, "Everyone", top_k=1) == ["Public"]

    with_database(scenario)


def test_only_vectors_of_the_model_that_embeds_the_question_are_compared() -> None:
    async def scenario(database: Database) -> None:
        await ingest(database, "Old model", "Badge in at the printer.", model="old-model")
        await ingest(database, "New model", "Badge in at the other printer.")

        assert await titles(retriever(database), "badge printer", "Staff") == ["New model"]
        old = retriever(database, model="old-model")
        assert await titles(old, "badge printer", "Staff") == ["Old model"]

    with_database(scenario)


def test_a_database_that_cannot_be_reached_is_a_retrieval_error() -> None:
    async def scenario(database: Database) -> None:
        pool = await asyncpg.create_pool("postgresql://nobody@127.0.0.1:1/none", min_size=0)
        search = Retriever(pool, HashingEmbedder(), min_similarity=0.1)

        with pytest.raises(RetrievalError):
            await search.search("printer", ["Staff"], top_k=8)
        await pool.close()

    with_database(scenario)
