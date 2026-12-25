"""POST /v1/embeddings: a ticket's text in, its vector out."""

import io
from collections.abc import Sequence
from typing import Any

import pytest
from fastapi.testclient import TestClient

from ticketflow_ai.app import create_app
from ticketflow_ai.llm.errors import (
    ModelError,
    ModelInputTooLongError,
    ModelRejectedError,
    ModelTimeoutError,
    ModelUnavailableError,
)
from ticketflow_ai.llm.fake import HashingEmbedder
from ticketflow_ai.llm.types import EmbeddingResult
from ticketflow_ai.services import Overrides

from .support import AUTHORIZATION, log_entries, make_settings

URL = "/v1/embeddings"


class ScriptedEmbedder(HashingEmbedder):
    def __init__(self, *, fits: int = 10_000, error: ModelError | None = None) -> None:
        super().__init__()
        self.fits = fits
        self.error = error
        self.lengths: list[int] = []

    async def embed_documents(self, texts: Sequence[str], *, purpose: str) -> EmbeddingResult:
        [text] = texts
        self.lengths.append(len(text))
        if self.error is not None:
            raise self.error
        if len(text) > self.fits:
            raise ModelInputTooLongError("is full", provider="fake", model=self.model)
        return await super().embed_documents(texts, purpose=purpose)


def post(body: Any, embedder: HashingEmbedder | None = None, **request: Any) -> Any:
    with TestClient(create_app(make_settings(), Overrides(embedder=embedder))) as client:
        return client.post(URL, json=body, **{"headers": AUTHORIZATION, **request})


def test_a_text_gets_the_vector_of_a_document_and_is_never_logged(log_output: io.StringIO) -> None:
    response = post({"text": " My secret  printer jams.\r\n"})

    assert response.status_code == 200
    body = response.json()
    assert body["model"] == "fake-hashing"
    assert body["embedding"] == list(HashingEmbedder().vector("My secret printer jams."))
    assert "Text embedded" in {entry["message"] for entry in log_entries(log_output)}
    assert "secret" not in log_output.getvalue()


def test_a_text_that_does_not_fit_the_model_is_shortened() -> None:
    embedder = ScriptedEmbedder(fits=1100)

    assert post({"text": "x" * 4000}, embedder).status_code == 200
    assert embedder.lengths == [4000, 2000, 1000]


def test_a_text_that_never_fits_is_a_coded_error() -> None:
    embedder = ScriptedEmbedder(fits=0)

    response = post({"text": "x" * 4000}, embedder)

    assert (response.status_code, response.json()["code"]) == (500, "model_input_too_long")
    assert embedder.lengths == [4000, 2000, 1000, 500]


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
    embedder = ScriptedEmbedder(error=error_type("failed", provider="fake", model="fake"))

    response = post({"text": "printer"}, embedder)

    assert (response.status_code, response.json()["code"]) == (status, code)


@pytest.mark.parametrize(
    "body", [{}, {"text": ""}, {"text": " \n\u0000 "}, {"text": "x" * 5001}, {"text": "x", "id": 1}]
)
def test_an_invalid_text_is_refused(body: dict[str, Any]) -> None:
    embedder = ScriptedEmbedder()

    assert post(body, embedder).status_code == 422
    assert embedder.lengths == []


def test_an_embedding_needs_the_service_key() -> None:
    assert post({"text": "printer"}, headers={}).status_code == 401
