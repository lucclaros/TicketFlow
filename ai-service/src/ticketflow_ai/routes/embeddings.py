"""POST /v1/embeddings: the TicketFlow API embeds a ticket's text, and stores the vector itself.
This service has no access to where it is stored (AD-03, R-001-5)."""

import logging
from typing import Annotated

from fastapi import APIRouter, Security
from fastapi.responses import JSONResponse
from pydantic import AfterValidator, Field

from ..errors import problem_response
from ..ingestion.text import normalize
from ..llm.errors import (
    ModelError,
    ModelInputTooLongError,
    ModelTimeoutError,
    ModelUnavailableError,
)
from ..runs import Wire, model_error_code
from ..security import SERVICE_PREFIX
from .dependencies import ServicesDep
from .retrieval import not_blank
from .service import SERVICE_KEY_SCHEME

logger = logging.getLogger("ticketflow_ai.embeddings")

router = APIRouter(
    prefix=SERVICE_PREFIX, tags=["embeddings"], dependencies=[Security(SERVICE_KEY_SCHEME)]
)

TEXT_MAX_LENGTH = 5000
"""More than a ticket's title and description can have."""

MIN_LENGTH = 500
"""A text is halved until it fits the model's context, but not below this."""


class EmbeddingRequest(Wire):
    text: Annotated[str, Field(max_length=TEXT_MAX_LENGTH), AfterValidator(not_blank)]


class EmbeddingAnswer(Wire):
    model: str
    embedding: list[float]


@router.post("/embeddings", response_model=EmbeddingAnswer)
async def embed(request: EmbeddingRequest, services: ServicesDep) -> EmbeddingAnswer | JSONResponse:
    """The vector of a text, to compare with those of other texts from here: every one is embedded
    as a document, because none of them is a question about the others."""
    text = normalize(request.text)
    while True:
        try:
            embedded = await services.embedder.embed_documents([text], purpose="ticket")
            break
        except ModelInputTooLongError as error:
            if len(text) // 2 < MIN_LENGTH:
                return problem_response(
                    500, model_error_code(error), "The text could not be embedded."
                )
            # A ticket says what it is about at the start.
            text = text[: len(text) // 2]
        except ModelError as error:
            waits = isinstance(error, ModelUnavailableError | ModelTimeoutError)
            return problem_response(
                503 if waits else 500, model_error_code(error), "The text could not be embedded."
            )

    # Never the text: it is a ticket's.
    logger.info("Text embedded", extra={"characters": len(text)})
    [vector] = embedded.vectors
    return EmbeddingAnswer(model=services.embedder.model, embedding=list(vector))
