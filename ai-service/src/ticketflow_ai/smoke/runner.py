"""The smoke run against the real local Ollama (P1.2, R-001-10).

It loads a model only when there is enough free physical memory (D-014), never pulls one (D-008),
keeps each model loaded for at most 2 minutes between its requests, and unloads both models at the
end, whatever the outcome (D-010).
"""

import asyncio
import math
from collections.abc import Callable, Sequence
from dataclasses import dataclass
from typing import Any

import httpx2

from ..llm import EMBEDDING_DIMENSIONS, ChatModel, Embedder, Message, ModelError, Usage
from ..llm.calls import JsonClient, Sleep
from ..llm.factory import ollama_calls
from ..llm.ollama import OllamaChatModel, OllamaEmbedder, unload
from ..memory import free_physical_memory
from ..settings import ModelSettings
from .cases import CASES, MODES, PURPOSE, CaseResult, Mode, run_case

GIB = 1024**3

UNLOAD_CHECKS = 10
"""How many times /api/ps is read, one second apart, until the unloaded models are gone."""

DOCUMENTS = (
    "To reset a forgotten password, open the sign-in page, choose Forgot password and follow the "
    "link in the email.",
    "Printer error E-104 appears after a paper jam: open the rear tray, remove the paper and "
    "restart the printer.",
    "If the VPN disconnects every few minutes, update the VPN client and use a wired connection.",
)
QUERY = "I cannot remember my password and cannot sign in."
EXPECTED_NEAREST = 0

CHAT_PROMPT = (
    Message("system", "You are a help-desk assistant. Answer in at most two sentences."),
    Message(
        "user",
        "A user cannot sign in after changing their password. What should a support agent check "
        "first?",
    ),
)
ANSWER_SHOWN = 400
"""Characters of the chat answer kept in the report, enough to judge it."""


@dataclass(frozen=True, slots=True)
class SmokeConfig:
    chat_model: str
    embedding_model: str
    min_free_bytes: int
    require_gpu: bool = False
    """D-015: each model must sit entirely in GPU memory, as /api/ps shows it."""


class SmokeError(Exception):
    """A step that cannot go on, such as a model that is not pulled."""


def tagged(model: str) -> str:
    """The name Ollama lists: a model without a tag is its `latest`."""
    return model if ":" in model else f"{model}:latest"


def gib(value: Any) -> float | None:
    if isinstance(value, int) and not isinstance(value, bool):
        return round(value / GIB, 2)
    return None


def usage_entry(usage: Usage) -> dict[str, Any]:
    return {
        "latencyMs": round(usage.latency_ms),
        "inputTokens": usage.input_tokens,
        "outputTokens": usage.output_tokens,
        "attempts": usage.attempts,
    }


def cosine(a: Sequence[float], b: Sequence[float]) -> float:
    dot = sum(x * y for x, y in zip(a, b, strict=True))
    norm = math.sqrt(sum(x * x for x in a)) * math.sqrt(sum(y * y for y in b))
    return dot / norm if norm else 0.0


async def run_smoke(
    settings: ModelSettings,
    client: httpx2.AsyncClient,
    config: SmokeConfig,
    *,
    free_memory: Callable[[], int | None] = free_physical_memory,
    sleep: Sleep = asyncio.sleep,
) -> dict[str, Any]:
    """Runs every step and returns the report. `report["result"]` is `completed`, `failed` or
    `refused`, when free memory is below the minimum and nothing was sent to Ollama."""
    free = free_memory()
    memory: dict[str, Any] = {
        "requiredFreeGiB": gib(config.min_free_bytes),
        "freeAtStartGiB": gib(free),
    }
    report: dict[str, Any] = {
        "ollama": {"url": str(settings.ollama_url)},
        "settings": {
            "timeoutSeconds": settings.model_timeout_seconds,
            "maxAttempts": settings.model_max_attempts,
            "keepAliveSeconds": settings.model_keep_alive_seconds,
            "think": settings.chat_think,
        },
        "memory": memory,
    }
    if free is None or free < config.min_free_bytes:
        report["result"] = "refused"
        report["error"] = (
            f"Free physical memory is {gib(free)} GiB, below the {gib(config.min_free_bytes)} GiB "
            "required before a model is loaded (D-014, D-015). Nothing was sent to Ollama."
        )
        return report

    calls = ollama_calls(settings, client)
    keep_alive = settings.model_keep_alive_seconds
    chat = OllamaChatModel(
        calls, model=config.chat_model, keep_alive_seconds=keep_alive, think=settings.chat_think
    )
    embedder = OllamaEmbedder(
        calls,
        model=config.embedding_model,
        dimensions=EMBEDDING_DIMENSIONS,
        keep_alive_seconds=keep_alive,
    )
    models = [config.chat_model, config.embedding_model]
    placement: dict[str, Any] = {}
    memory["models"] = placement
    may_be_loaded = False
    try:
        version = await calls.get("/api/version")
        report["ollama"]["version"] = version.get("version")
        report["models"] = await _pulled(calls, models)

        may_be_loaded = True
        # Ollama may keep one model loaded at a time (D-015), so each one is looked at right after
        # its first use.
        report["embedding"] = await _embedding_check(embedder)
        memory["freeAfterEmbeddingGiB"] = gib(free_memory())
        placement[config.embedding_model] = await _placement(calls, config.embedding_model, config)
        report["chat"] = await _chat_check(chat)
        memory["freeAfterChatGiB"] = gib(free_memory())
        placement[config.chat_model] = await _placement(calls, config.chat_model, config)
        report["toolCalling"] = {mode: await _tool_calling(chat, mode) for mode in MODES}
        report["result"] = "completed"
    except (ModelError, SmokeError) as error:
        report["result"] = "failed"
        report["error"] = str(error)
    finally:
        if may_be_loaded:
            report["unload"] = await _unload(calls, models, sleep)
    return report


async def _pulled(calls: JsonClient, models: list[str]) -> dict[str, Any]:
    body = await calls.get("/api/tags")
    listed = body.get("models")
    local = {
        entry["name"]: entry
        for entry in (listed if isinstance(listed, list) else [])
        if isinstance(entry, dict) and isinstance(entry.get("name"), str)
    }
    missing = [model for model in models if tagged(model) not in local]
    if missing:
        raise SmokeError(
            f"Not pulled: {', '.join(missing)}. The smoke command never pulls a model (D-008)."
        )
    return {model: {"sizeOnDiskGiB": gib(local[tagged(model)].get("size"))} for model in models}


async def _embedding_check(embedder: Embedder) -> dict[str, Any]:
    documents = await embedder.embed_documents(DOCUMENTS, purpose=PURPOSE)
    query = await embedder.embed_query(QUERY, purpose=PURPOSE)
    similarities = [cosine(query.vectors[0], vector) for vector in documents.vectors]
    nearest = max(range(len(similarities)), key=similarities.__getitem__)
    return {
        "dimensions": len(query.vectors[0]),
        "similarities": [round(value, 3) for value in similarities],
        "nearestIsExpected": nearest == EXPECTED_NEAREST,
        "documents": usage_entry(documents.usage),
        "query": usage_entry(query.usage),
    }


async def _chat_check(chat: ChatModel) -> dict[str, Any]:
    result = await chat.chat(CHAT_PROMPT, purpose=PURPOSE)
    return {"answer": result.content[:ANSWER_SHOWN], **usage_entry(result.usage)}


async def _loaded(calls: JsonClient) -> dict[str, Any]:
    """What /api/ps says about each loaded model: its memory, the part of it in GPU memory, and its
    context length."""
    body = await calls.get("/api/ps")
    listed = body.get("models")
    return {
        entry["name"]: _place(entry)
        for entry in (listed if isinstance(listed, list) else [])
        if isinstance(entry, dict) and isinstance(entry.get("name"), str)
    }


def _place(entry: dict[str, Any]) -> dict[str, Any]:
    size, vram = entry.get("size"), entry.get("size_vram")
    on_gpu = isinstance(size, int) and isinstance(vram, int) and 0 < size <= vram
    return {
        "sizeGiB": gib(size),
        "vramGiB": gib(vram),
        "onGpu": on_gpu,
        "contextLength": entry.get("context_length"),
    }


async def _placement(calls: JsonClient, model: str, config: SmokeConfig) -> dict[str, Any] | None:
    """Where the model sits right after its first use. With `require_gpu`, a model that is not
    entirely in GPU memory stops the run (D-015, rule 4)."""
    place: dict[str, Any] | None = (await _loaded(calls)).get(tagged(model))
    if not config.require_gpu:
        return place
    if place is None:
        raise SmokeError(f"{model} is not listed by /api/ps after its first request (D-015).")
    if not place["onGpu"]:
        raise SmokeError(
            f"{model} is not entirely on the GPU: {place['vramGiB']} of {place['sizeGiB']} GiB "
            "in GPU memory (D-015)."
        )
    return place


async def _tool_calling(chat: ChatModel, mode: Mode) -> dict[str, Any]:
    results = [await run_case(chat, case, mode) for case in CASES]
    usages = [result.usage for result in results if result.usage is not None]
    latency = sum(usage.latency_ms for usage in usages)
    return {
        "cases": len(results),
        "correct": sum(1 for result in results if result.outcome == "correct"),
        "toolCalls": sum(len(result.calls) for result in results),
        "validToolCalls": sum(result.valid_calls for result in results),
        "latencyMs": round(latency),
        "meanLatencyMs": round(latency / len(usages)) if usages else None,
        "inputTokens": sum(usage.input_tokens for usage in usages),
        "outputTokens": sum(usage.output_tokens for usage in usages),
        "results": [_case_entry(result) for result in results],
    }


def _case_entry(result: CaseResult) -> dict[str, Any]:
    entry: dict[str, Any] = {
        "case": result.case,
        "outcome": result.outcome,
        "calls": list(result.calls),
        "validCalls": result.valid_calls,
    }
    if result.usage is not None:
        entry |= usage_entry(result.usage)
    if result.error is not None:
        entry["error"] = result.error
    return entry


async def _unload(calls: JsonClient, models: list[str], sleep: Sleep) -> dict[str, Any]:
    """Asks Ollama to unload each model, then reads /api/ps until they are gone."""
    errors: dict[str, str] = {}
    for model in models:
        try:
            await unload(calls, model)
        except ModelError as error:
            errors[model] = error.reason
    still_loaded = list(models)
    for check in range(UNLOAD_CHECKS):
        if check:
            await sleep(1.0)
        try:
            loaded = await _loaded(calls)
        except ModelError as error:
            errors["/api/ps"] = error.reason
            break
        still_loaded = [model for model in models if tagged(model) in loaded]
        if not still_loaded:
            break
    entry: dict[str, Any] = {"requested": models, "stillLoaded": still_loaded}
    if errors:
        entry["errors"] = errors
    return entry
