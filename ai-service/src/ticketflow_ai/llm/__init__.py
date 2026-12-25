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
from .factory import EMBEDDING_DIMENSIONS, Models, ollama_calls, ollama_client, open_models
from .types import (
    ChatResult,
    EmbeddingResult,
    JsonObject,
    Message,
    Prices,
    ToolCall,
    ToolSpec,
    Usage,
)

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
    "Prices",
    "RetryPolicy",
    "ToolCall",
    "ToolSpec",
    "Usage",
    "ollama_calls",
    "ollama_client",
    "open_models",
]
