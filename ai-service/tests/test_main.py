import json
import logging
from collections.abc import Iterator

import pytest
import uvicorn

from ticketflow_ai.__main__ import main
from ticketflow_ai.settings import is_loopback

from .support import SERVICE_KEY


class FakeServer:
    """Stands in for uvicorn.Server: records the configuration instead of listening."""

    started: list[uvicorn.Config]

    def __init__(self, config: uvicorn.Config) -> None:
        self.config = config

    async def serve(self) -> None:
        FakeServer.started.append(self.config)


@pytest.fixture
def fake_server(monkeypatch: pytest.MonkeyPatch) -> Iterator[type[FakeServer]]:
    FakeServer.started = []
    monkeypatch.setattr(uvicorn, "Server", FakeServer)
    root = logging.getLogger()
    handlers, level = root.handlers[:], root.level
    yield FakeServer
    root.handlers = handlers
    root.setLevel(level)


def test_main_refuses_invalid_settings_without_repeating_them(
    monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    monkeypatch.setenv("TICKETFLOW_AI_SERVICE_KEY", "a-short-secret-value")

    with pytest.raises(SystemExit) as caught:
        main()

    assert caught.value.code == 2
    error = capsys.readouterr().err
    assert "TICKETFLOW_AI_SERVICE_KEY: must be at least 32 characters" in error
    assert "a-short-secret-value" not in error


def test_main_starts_uvicorn_on_loopback_without_its_access_log(
    monkeypatch: pytest.MonkeyPatch, fake_server: type[FakeServer]
) -> None:
    monkeypatch.setenv("TICKETFLOW_AI_SERVICE_KEY", SERVICE_KEY)

    main()

    [config] = fake_server.started
    assert (config.host, config.port) == ("127.0.0.1", 8090)
    assert config.access_log is False
    assert config.log_config is None
    assert config.server_header is False


def test_main_warns_when_the_address_is_not_loopback(
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
    fake_server: type[FakeServer],
) -> None:
    monkeypatch.setenv("TICKETFLOW_AI_SERVICE_KEY", SERVICE_KEY)
    monkeypatch.setenv("TICKETFLOW_AI_HOST", "0.0.0.0")

    main()

    [entry] = [json.loads(line) for line in capsys.readouterr().out.splitlines()]
    assert entry["level"] == "WARNING"
    assert "Listening on 0.0.0.0, which is not a loopback address" in entry["message"]
    assert fake_server.started[0].host == "0.0.0.0"


@pytest.mark.parametrize(
    ("host", "expected"),
    [
        ("127.0.0.1", True),
        ("::1", True),
        ("localhost", True),
        ("0.0.0.0", False),
        ("192.168.1.10", False),
        ("ai.example.org", False),
    ],
)
def test_is_loopback(host: str, expected: bool) -> None:
    assert is_loopback(host) is expected
