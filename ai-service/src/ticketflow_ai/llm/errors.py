"""Why a model call failed.

Messages name the provider, the model and the reason. They never include the prompt or the model's
answer, which may hold ticket text.
"""

from decimal import Decimal

from .types import Usage


class ModelError(Exception):
    code = "model_unavailable"
    """What a run reports, and what the record of the failed call says."""

    def __init__(
        self,
        reason: str,
        *,
        provider: str,
        model: str,
        attempts: int = 1,
        usage: Usage | None = None,
    ) -> None:
        super().__init__(f"{provider} model {model!r}: {reason}")
        self.reason = reason
        self.provider = provider
        self.model = model
        self.attempts = attempts
        self.usage = usage
        """What the provider reported for an answer that could not be used."""

    def failed_usage(self, purpose: str, latency_ms: float) -> Usage:
        """The record of the failed call (AD-09)."""
        reported = self.usage
        return Usage(
            provider=self.provider,
            model=self.model,
            purpose=purpose,
            input_tokens=reported.input_tokens if reported else 0,
            output_tokens=reported.output_tokens if reported else 0,
            latency_ms=latency_ms,
            attempts=self.attempts,
            cost=reported.cost if reported else Decimal(0),
            error=self.code,
        )


class ModelUnavailableError(ModelError):
    """The provider could not be reached, or kept answering 429 or 5xx."""


class ModelTimeoutError(ModelError):
    """Every attempt timed out."""

    code = "model_timeout"


class ModelRejectedError(ModelError):
    """The provider refused the request with a 4xx. Not retried: the same request fails again."""

    code = "model_rejected"


class ModelInputTooLongError(ModelRejectedError):
    """The prompt, alone or with its answer, does not fit the model's context, and nothing was cut
    to make it fit. The same call with less text can work."""

    code = "model_input_too_long"


class ModelOutputError(ModelError):
    """The answer does not have the expected shape. Not retried: AD-08's repair step handles it."""

    code = "model_output_invalid"
