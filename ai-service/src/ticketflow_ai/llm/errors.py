"""Why a model call failed.

Messages name the provider, the model and the reason. They never include the prompt or the model's
answer, which may hold ticket text.
"""


class ModelError(Exception):
    def __init__(self, reason: str, *, provider: str, model: str, attempts: int = 1) -> None:
        super().__init__(f"{provider} model {model!r}: {reason}")
        self.reason = reason
        self.provider = provider
        self.model = model
        self.attempts = attempts


class ModelUnavailableError(ModelError):
    """The provider could not be reached, or kept answering 429 or 5xx."""


class ModelTimeoutError(ModelError):
    """Every attempt timed out."""


class ModelRejectedError(ModelError):
    """The provider refused the request with a 4xx. Not retried: the same request fails again."""


class ModelInputTooLongError(ModelRejectedError):
    """The prompt, alone or with its answer, does not fit the model's context, and nothing was cut
    to make it fit. The same call with less text can work."""


class ModelOutputError(ModelError):
    """The answer does not have the expected shape. Not retried: AD-08's repair step handles it."""
