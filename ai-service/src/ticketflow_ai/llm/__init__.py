"""The model layer (AD-09): chat models and embedders behind two small interfaces."""

from .base import ChatModel, Embedder
from .calls import JsonClient, RetryPolicy
from .errors import (
    ModelError,
    ModelInputTooLongError,
    ModelOutputError,
    ModelRejectedError,
    ModelTimeoutError,
    ModelUnavailableError,
)
from .factory import EMBEDDING_DIMENSIONS, Models, build_models, ollama_calls, ollama_client
from .types import ChatResult, EmbeddingResult, JsonObject, Message, ToolCall, ToolSpec, Usage

__all__ = [
    "EMBEDDING_DIMENSIONS",
    "ChatModel",
    "ChatResult",
    "Embedder",
    "EmbeddingResult",
    "JsonClient",
    "JsonObject",
    "Message",
    "ModelError",
    "ModelInputTooLongError",
    "ModelOutputError",
    "ModelRejectedError",
    "ModelTimeoutError",
    "ModelUnavailableError",
    "Models",
    "RetryPolicy",
    "ToolCall",
    "ToolSpec",
    "Usage",
    "build_models",
    "ollama_calls",
    "ollama_client",
]
