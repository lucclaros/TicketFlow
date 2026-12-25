"""POST /v1/retrieval/search: the TicketFlow API searches the knowledge base (P3.1)."""

import logging
from typing import Annotated
from uuid import UUID

from fastapi import APIRouter, Security
from fastapi.responses import JSONResponse
from pydantic import AfterValidator, Field

from ..errors import problem_response
from ..ingestion.text import normalize
from ..llm.errors import ModelError, ModelTimeoutError, ModelUnavailableError
from ..retrieval import Audience, RetrievalError
from ..runs import Wire, model_error_code
from ..security import SERVICE_PREFIX
from .dependencies import ServicesDep
from .service import SERVICE_KEY_SCHEME

logger = logging.getLogger("ticketflow_ai.retrieval")

router = APIRouter(
    prefix=SERVICE_PREFIX, tags=["retrieval"], dependencies=[Security(SERVICE_KEY_SCHEME)]
)

QUERY_MAX_LENGTH = 500


def _not_blank(value: str) -> str:
    if not normalize(value):
        raise ValueError("must not be blank")
    return value


class SearchRequest(Wire):
    query: Annotated[str, Field(max_length=QUERY_MAX_LENGTH), AfterValidator(_not_blank)]
    audiences: list[Audience] = Field(min_length=1, max_length=2)
    """What the search may read. The API computes it from its user's role: it has no default."""
    top_k: int = Field(default=8, ge=1, le=20)


class SearchResult(Wire):
    chunk_id: UUID
    document_id: UUID
    title: str
    heading: str | None
    page: int | None
    text: str
    similarity: float


class SearchAnswer(Wire):
    model: str
    results: list[SearchResult]


@router.post("/retrieval/search", response_model=SearchAnswer)
async def search(request: SearchRequest, services: ServicesDep) -> SearchAnswer | JSONResponse:
    """The nearest passages, best first, and none when nothing is similar enough."""
    retriever = services.retriever
    if retriever is None:
        return problem_response(
            503, "retrieval_not_configured", "The service has no database to search."
        )
    try:
        passages = await retriever.search(request.query, request.audiences, top_k=request.top_k)
    except RetrievalError as error:
        logger.warning("The database could not be searched", extra={"error": str(error)})
        return problem_response(503, "database_unavailable", "The database could not be searched.")
    except ModelError as error:
        waits = isinstance(error, ModelUnavailableError | ModelTimeoutError)
        return problem_response(
            503 if waits else 500, model_error_code(error), "The question could not be embedded."
        )

    # Never the question: it can hold a ticket's text.
    logger.info("Knowledge base searched", extra={"results": len(passages), "topK": request.top_k})
    return SearchAnswer(
        model=retriever.model,
        results=[
            SearchResult(
                chunk_id=passage.chunk_id,
                document_id=passage.document_id,
                title=passage.title,
                heading=passage.heading,
                page=passage.page,
                text=passage.text,
                similarity=round(passage.similarity, 4),
            )
            for passage in passages
        ],
    )
