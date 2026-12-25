import asyncio
from pathlib import Path
from typing import Any

import pytest
from pydantic import ValidationError

from ticketflow_ai.llm.factory import open_embedder
from ticketflow_ai.settings import (
    ENV_PREFIX,
    ModelSettings,
    Settings,
    SmokeSettings,
    WorkerSettings,
    describe_errors,
)

from .support import ENV_EXAMPLE, SERVICE_KEY, make_settings


def test_defaults(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("TICKETFLOW_AI_SERVICE_KEY", SERVICE_KEY)

    settings = Settings(_env_file=None)

    assert settings.service_key.get_secret_value() == SERVICE_KEY
    assert settings.host == "127.0.0.1"
    assert settings.port == 8090
    assert settings.log_level == "INFO"
    assert settings.docs_enabled is False
    assert (settings.chat_provider, settings.embedding_provider) == ("fake", "fake")


def test_the_dotenv_file_is_read_and_its_empty_values_mean_the_default(tmp_path: Path) -> None:
    env_file = tmp_path / "service.env"
    env_file.write_text(
        f"TICKETFLOW_AI_SERVICE_KEY={SERVICE_KEY}\n"
        "TICKETFLOW_AI_PORT=9001\n"
        "TICKETFLOW_AI_HOST=\n"
        "TICKETFLOW_AI_LOG_LEVEL=debug\n",
        encoding="utf-8",
    )

    settings = Settings(_env_file=env_file)

    assert settings.port == 9001
    assert settings.host == "127.0.0.1"
    assert settings.log_level == "DEBUG"


def test_the_default_dotenv_file_is_the_one_in_the_working_directory(tmp_path: Path) -> None:
    # The autouse fixture made tmp_path the working directory.
    (tmp_path / ".env").write_text(f"TICKETFLOW_AI_SERVICE_KEY={SERVICE_KEY}\n", encoding="utf-8")

    assert Settings().service_key.get_secret_value() == SERVICE_KEY


def test_environment_variables_win_over_the_dotenv_file(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    env_file = tmp_path / "service.env"
    env_file.write_text(
        f"TICKETFLOW_AI_SERVICE_KEY={SERVICE_KEY}\nTICKETFLOW_AI_PORT=9001\n", encoding="utf-8"
    )
    monkeypatch.setenv("TICKETFLOW_AI_PORT", "9002")

    assert Settings(_env_file=env_file).port == 9002


def test_the_service_key_is_required() -> None:
    with pytest.raises(ValidationError) as caught:
        Settings(_env_file=None)

    assert "TICKETFLOW_AI_SERVICE_KEY: Field required" in describe_errors(caught.value)


@pytest.mark.parametrize(
    ("variable", "value"),
    [
        ("SERVICE_KEY", "a-key-of-31-characters-is-short"),
        ("PORT", "70000"),
        ("LOG_LEVEL", "LOUDEST"),
        ("CHAT_PROVIDER", "unknown-provider"),
        ("EMBEDDING_PROVIDER", "unknown-provider"),
        ("OLLAMA_URL", "not-a-url"),
        ("MODEL_TIMEOUT_SECONDS", "-5"),
        ("MODEL_TIMEOUT_SECONDS", "601"),
        ("MODEL_MAX_ATTEMPTS", "-2"),
        ("MODEL_MAX_ATTEMPTS", "6"),
        # D-010: Ollama keeps a model loaded for at most 2 minutes after a request.
        ("MODEL_KEEP_ALIVE_SECONDS", "121"),
        ("MODEL_KEEP_ALIVE_SECONDS", "-1"),
    ],
)
def test_invalid_values_are_refused_without_repeating_them(
    monkeypatch: pytest.MonkeyPatch, variable: str, value: str
) -> None:
    monkeypatch.setenv("TICKETFLOW_AI_SERVICE_KEY", SERVICE_KEY)
    monkeypatch.setenv(ENV_PREFIX + variable, value)

    with pytest.raises(ValidationError) as caught:
        Settings(_env_file=None)

    message = describe_errors(caught.value)
    assert f"{ENV_PREFIX}{variable}: " in message
    assert value not in message


def test_a_misspelt_variable_in_the_dotenv_file_is_refused_without_its_value(
    tmp_path: Path,
) -> None:
    env_file = tmp_path / "service.env"
    env_file.write_text(
        f"TICKETFLOW_AI_SERVICE_KEY={SERVICE_KEY}\nTICKETFLOW_AI_SERVCE_KEY=misspelt-secret-value\n",
        encoding="utf-8",
    )

    with pytest.raises(ValidationError) as caught:
        Settings(_env_file=env_file)

    message = describe_errors(caught.value)
    assert "TICKETFLOW_AI_SERVCE_KEY: " in message
    assert "misspelt-secret-value" not in message


def test_the_model_settings_defaults() -> None:
    settings = ModelSettings(_env_file=None)

    assert str(settings.ollama_url) == "http://127.0.0.1:11434/"
    assert (settings.chat_model, settings.embedding_model) == ("qwen3:1.7b", "nomic-embed-text")
    assert settings.model_timeout_seconds == 120
    assert settings.model_max_attempts == 3
    assert settings.model_keep_alive_seconds == 120
    assert settings.chat_think is False


def test_the_model_settings_need_no_service_key_and_ignore_the_other_variables(
    tmp_path: Path,
) -> None:
    env_file = tmp_path / "service.env"
    env_file.write_text(
        f"TICKETFLOW_AI_SERVICE_KEY={SERVICE_KEY}\n"
        "TICKETFLOW_AI_PORT=9001\n"
        "TICKETFLOW_AI_CHAT_MODEL=small-chat:1b\n",
        encoding="utf-8",
    )

    assert ModelSettings(_env_file=env_file).chat_model == "small-chat:1b"
    assert ModelSettings(_env_file=None).chat_model == "qwen3:1.7b"


PAID: dict[str, Any] = {
    "chat_provider": "anthropic",
    "chat_model": "claude-opus-5-6",
    "chat_input_price": 4,
    "chat_output_price": 20,
    "anthropic_api_key": "not-a-real-key",
}


@pytest.mark.parametrize("missing", sorted(PAID.keys() - {"chat_provider"}))
def test_a_paid_chat_model_needs_its_key_its_name_and_its_prices(missing: str) -> None:
    assert ModelSettings(_env_file=None, **PAID).chat_effort == "medium"

    with pytest.raises(ValidationError) as caught:
        ModelSettings(_env_file=None, **{k: v for k, v in PAID.items() if k != missing})

    message = describe_errors(caught.value)
    assert message.endswith(f"a paid provider also needs {ENV_PREFIX}{missing.upper()}")
    assert "not-a-real-key" not in message


def test_each_process_needs_the_keys_of_the_providers_it_calls() -> None:
    chat = {name: value for name, value in PAID.items() if name != "anthropic_api_key"}
    embeddings: dict[str, Any] = {"embedding_provider": "openai"}

    # The worker only embeds, and the smoke command only uses Ollama.
    assert WorkerSettings(_env_file=None, **chat).anthropic_api_key is None
    assert SmokeSettings(_env_file=None, **{**chat, **embeddings}).openai_api_key is None
    with pytest.raises(ValidationError, match="OPENAI_API_KEY"):
        WorkerSettings(_env_file=None, **embeddings)
    with pytest.raises(ValidationError, match="ANTHROPIC_API_KEY"):
        make_settings(**chat)


def test_the_worker_opens_the_embedder_without_the_chat_providers_key() -> None:
    chat = {name: value for name, value in PAID.items() if name != "anthropic_api_key"}

    async def work() -> str:
        async with open_embedder(WorkerSettings(_env_file=None, **chat)) as embedder:
            return embedder.provider

    assert asyncio.run(work()) == "fake"


def test_a_blank_key_is_a_missing_one() -> None:
    with pytest.raises(ValidationError, match="ANTHROPIC_API_KEY"):
        ModelSettings(_env_file=None, **{**PAID, "anthropic_api_key": "  "})


def test_openais_embeddings_need_their_key_their_model_and_their_price() -> None:
    with pytest.raises(ValidationError) as caught:
        ModelSettings(_env_file=None, embedding_provider="openai")

    names = ["OPENAI_API_KEY", "EMBEDDING_MODEL", "EMBEDDING_INPUT_PRICE"]
    assert describe_errors(caught.value).endswith(", ".join(ENV_PREFIX + name for name in names))


def test_the_keys_of_the_providers_are_hidden_when_settings_are_shown() -> None:
    settings = ModelSettings(_env_file=None, **PAID)

    assert "not-a-real-key" not in repr(settings) + settings.model_dump_json()


def test_the_service_key_is_hidden_when_settings_are_shown() -> None:
    settings = make_settings()

    assert SERVICE_KEY not in repr(settings)
    assert SERVICE_KEY not in str(settings)
    assert SERVICE_KEY not in settings.model_dump_json()


def test_env_example_lists_every_setting_without_a_value() -> None:
    entries: dict[str, str] = {}
    for line in ENV_EXAMPLE.read_text(encoding="utf-8").splitlines():
        if line and not line.startswith("#"):
            name, _, value = line.partition("=")
            entries[name] = value

    assert set(entries) == {ENV_PREFIX + name.upper() for name in Settings.model_fields}
    assert set(entries.values()) == {""}
