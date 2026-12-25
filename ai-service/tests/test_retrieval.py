"""POST /v1/retrieval/search with a retriever in memory. Its SQL is tested against PostgreSQL in
test_retrieval_database.py."""

import asyncio
import io
from collections.abc import Callable, Sequence
from typing import Any
from uuid import UUID

import pytest
from fastapi.testclient import TestClient

from ticketflow_ai.app import create_app
from ticketflow_ai.llm.errors import (
    ModelError,
    ModelRejectedError,
    ModelTimeoutError,
    ModelUnavailableError,
)
from ticketflow_ai.llm.fake import HashingEmbedder
from ticketflow_ai.llm.types import Usage
from ticketflow_ai.retrieval import Audience, Passage, RetrievalError, Retriever
from ticketflow_ai.services import Overrides

from .support import AUTHORIZATION, log_entries, make_settings

URL = "/v1/retrieval/search"
CHUNK = UUID("0193a5b0-0000-7000-8000-000000000001")
DOCUMENT = UUID("0193a5b0-0000-7000-8000-000000000002")
PASSAGE = Passage(CHUNK, DOCUMENT, "VPN", "VPN > Connect", None, "Open the client.", 0.712345)


class FakeRetriever(Retriever):
    def __init__(self, error: Exception | None = None) -> None:
        super().__init__(None, HashingEmbedder(), min_similarity=0.5)
        self.error = error
        self.searches: list[tuple[str, list[str], int]] = []

    async def search(
        self,
        query: str,
        audiences: Sequence[Audience],
        *,
        top_k: int,
        record: Callable[[Usage], None] | None = None,
    ) -> list[Passage]:
        self.searches.append((query, list(audiences), top_k))
        if self.error is not None:
            raise self.error
        return [PASSAGE]


def post(retriever: Retriever | None, body: dict[str, Any], **request: Any) -> Any:
    with TestClient(create_app(make_settings(), Overrides(retriever=retriever))) as client:
        return client.post(URL, json=body, **{"headers": AUTHORIZATION, **request})


def test_a_search_answers_the_passages_and_never_logs_the_question(log_output: io.StringIO) -> None:
    retriever = FakeRetriever()

    response = post(retriever, {"query": "my secret question", "audiences": ["Everyone"]})

    assert response.status_code == 200
    assert response.json() == {
        "model": "fake-hashing",
        "results": [
            {
                "chunkId": str(CHUNK),
                "documentId": str(DOCUMENT),
                "title": "VPN",
                "heading": "VPN > Connect",
                "page": None,
                "text": "Open the client.",
                "similarity": 0.7123,
            }
        ],
    }
    assert retriever.searches == [("my secret question", ["Everyone"], 8)]
    assert "Knowledge base searched" in {entry["message"] for entry in log_entries(log_output)}
    assert "secret question" not in log_output.getvalue()


def test_a_search_needs_the_service_key() -> None:
    retriever = FakeRetriever()

    response = post(retriever, {"query": "vpn", "audiences": ["Everyone"]}, headers={})

    assert response.status_code == 401
    assert retriever.searches == []


@pytest.mark.parametrize(
    "body",
    [
        {"query": "vpn"},
        {"query": "vpn", "audiences": []},
        {"query": "vpn", "audiences": ["Public"]},
        {"query": " \n\u0000 ", "audiences": ["Staff"]},
        {"query": "x" * 501, "audiences": ["Staff"]},
        {"query": "vpn", "audiences": ["Staff"], "topK": 0},
        {"query": "vpn", "audiences": ["Staff"], "topK": 21},
    ],
)
def test_an_invalid_search_is_refused(body: dict[str, Any]) -> None:
    retriever = FakeRetriever()

    assert post(retriever, body).status_code == 422
    assert retriever.searches == []


@pytest.mark.parametrize(
    ("error_type", "status", "code"),
    [
        (ModelUnavailableError, 503, "model_unavailable"),
        (ModelTimeoutError, 503, "model_timeout"),
        (ModelRejectedError, 500, "model_rejected"),
    ],
)
def test_a_model_that_fails_is_a_coded_error(
    error_type: type[ModelError], status: int, code: str
) -> None:
    error = error_type("down", provider="ollama", model="nomic-embed-text")

    response = post(FakeRetriever(error), {"query": "vpn", "audiences": ["Staff"]})

    assert (response.status_code, response.json()["code"]) == (status, code)


def test_a_database_that_fails_or_is_not_configured_answers_503() -> None:
    body = {"query": "vpn", "audiences": ["Staff"]}

    down = post(FakeRetriever(RetrievalError("ConnectionRefusedError")), body)
    missing = post(None, body)

    assert (down.status_code, down.json()["code"]) == (503, "database_unavailable")
    assert (missing.status_code, missing.json()["code"]) == (503, "retrieval_not_configured")


def test_a_question_without_letters_or_digits_finds_nothing_and_embeds_nothing() -> None:
    # Without a pool, a search that went on would fail.
    retriever = Retriever(None, HashingEmbedder(), min_similarity=0.0)
    usage: list[Usage] = []

    found = asyncio.run(retriever.search("?! ...", ["Staff"], top_k=8, record=usage.append))

    assert found == []
    assert usage == []


def test_the_minimum_similarity_depends_on_the_provider_unless_set() -> None:
    assert make_settings().effective_min_similarity == 0.1
    assert make_settings(embedding_provider="ollama").effective_min_similarity == 0.6
    assert make_settings(retrieval_min_similarity=0.0).effective_min_similarity == 0.0
