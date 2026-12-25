"""The passages a run gives the model as numbered sources, what its result keeps of them, and the
trace's words for what a run looked up."""

from typing import Any

from .api_client import SimilarTickets
from .retrieval import Passage


def within_budget(passages: list[Passage], budget: int) -> list[Passage]:
    """The nearest passages that fit in `budget` characters, whole, and always the first one."""
    kept: list[Passage] = []
    used = 0
    for passage in passages:
        if kept and used + len(passage.text) > budget:
            break
        kept.append(passage)
        used += len(passage.text)
    return kept


def found_summary(found: int, kept: int, subject: str) -> str:
    """The trace's words for a search."""
    if not found:
        return f"Found no passage similar enough to the {subject}."
    passages = f"Found {found} passage{'' if found == 1 else 's'}"
    return f"{passages}." if kept == found else f"{passages}, and kept the nearest {kept}."


def similar_summary(similar: SimilarTickets) -> str:
    """The trace's words for a search of similar tickets."""
    if not similar.ready:
        return "Found no similar ticket: this one is not ready to be compared yet."
    if not similar.items:
        return "Found no ticket similar enough."
    return f"Found similar tickets: {', '.join(f'#{ticket.number}' for ticket in similar.items)}."


def prompt_sources(sources: list[Passage]) -> list[dict[str, Any]]:
    """Numbered from 1, for a prompt in JSON: no text in a document can close its block (AD-08)."""
    return [
        {
            "id": number,
            "document": source.title,
            "section": source.heading,
            "text": source.text,
        }
        for number, source in enumerate(sources, start=1)
    ]


def result_source(passage: Passage) -> dict[str, Any]:
    return {
        "chunkId": str(passage.chunk_id),
        "documentId": str(passage.document_id),
        "title": passage.title,
        "heading": passage.heading,
        "page": passage.page,
        "text": passage.text,
        "similarity": round(passage.similarity, 4),
    }
