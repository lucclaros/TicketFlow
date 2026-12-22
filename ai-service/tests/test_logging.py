import io
import json
import logging
import re

import pytest
from fastapi import Request
from fastapi.testclient import TestClient

from ticketflow_ai.app import create_app
from ticketflow_ai.logs import (
    QUIET_LOGGERS,
    REDACTED,
    UVICORN_LOGGERS,
    configure_logging,
    register_secret,
)

from .support import (
    AUTHORIZATION,
    SERVICE_KEY,
    WRONG_KEY,
    log_entries,
    make_settings,
    preserved_logging,
)

RUN_TOKEN = "known-run-token-0123456789-abcdefghij"
QUERY_SECRET = "known-query-secret-0123456789"
BODY_SECRET = "known-body-secret-0123456789"


def test_each_request_logs_one_json_line_with_the_request_id(
    client: TestClient, log_output: io.StringIO
) -> None:
    response = client.get("/v1/ping", headers={**AUTHORIZATION, "X-Request-ID": "api-1234"})

    assert response.headers["x-request-id"] == "api-1234"
    [entry] = log_entries(log_output)
    duration = entry.pop("durationMs")
    time = entry.pop("time")
    assert entry == {
        "level": "INFO",
        "logger": "ticketflow_ai.access",
        "message": "GET /v1/ping 200",
        "requestId": "api-1234",
        "method": "GET",
        "path": "/v1/ping",
        "status": 200,
    }
    assert isinstance(duration, float)
    assert re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z", time)


def test_a_refused_request_is_logged_with_its_status(
    client: TestClient, log_output: io.StringIO
) -> None:
    client.get("/v1/ping", headers={"X-Request-ID": "api-5678"})

    [entry] = log_entries(log_output)
    assert (entry["requestId"], entry["status"], entry["level"]) == ("api-5678", 401, "INFO")


def test_health_checks_are_logged_at_debug_level(
    client: TestClient, log_output: io.StringIO
) -> None:
    client.get("/health")

    [entry] = log_entries(log_output)
    assert (entry["path"], entry["level"]) == ("/health", "DEBUG")


@pytest.mark.parametrize(
    "incoming",
    [
        "0HN7A8B9C0D1E:00000001",
        "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
        "3f2b8c1e-6a4d-4f6e-9d2a-1b5c7e9f0a3d",
    ],
)
def test_request_ids_from_the_api_are_kept(client: TestClient, incoming: str) -> None:
    response = client.get("/health", headers={"X-Request-ID": incoming})

    assert response.headers["x-request-id"] == incoming


@pytest.mark.parametrize("incoming", [None, "", "has space", "x" * 129, "-leading", "a;b", "<a>"])
def test_a_missing_or_invalid_request_id_is_replaced(
    client: TestClient, incoming: str | None
) -> None:
    headers = {} if incoming is None else {"X-Request-ID": incoming}

    response = client.get("/health", headers=headers)

    assert re.fullmatch(r"[0-9a-f]{32}", response.headers["x-request-id"])


def test_known_secret_values_never_reach_the_logs(log_output: io.StringIO) -> None:
    app = create_app(make_settings())
    careless = logging.getLogger("tests.careless")

    @app.get("/v1/test/careless")
    def careless_route(request: Request) -> None:
        # Code that logs what it must not, then fails with the key in its error message.
        careless.warning(
            "run token %s, authorization %s",
            request.headers["x-run-token"],
            request.headers["authorization"],
        )
        raise RuntimeError(f"the upstream refused the key {SERVICE_KEY}")

    credentials = {**AUTHORIZATION, "X-Run-Token": RUN_TOKEN}
    with TestClient(app) as client:
        assert client.get(
            "/v1/ping", headers=credentials, params={"token": QUERY_SECRET}
        ).is_success
        wrong = {"Authorization": f"Bearer {WRONG_KEY}", "X-Run-Token": RUN_TOKEN}
        assert client.get("/v1/ping", headers=wrong).status_code == 401
        posted = client.post("/v1/ping", headers=credentials, json={"token": BODY_SECRET})
        assert posted.status_code == 405
        assert (
            client.get("/v1/missing", headers=credentials, params={"key": QUERY_SECRET}).status_code
            == 404
        )
        assert client.get("/v1/test/careless", headers=credentials).status_code == 500

    output = log_output.getvalue()
    for known in (SERVICE_KEY, WRONG_KEY, RUN_TOKEN, QUERY_SECRET, BODY_SECRET):
        assert known not in output
    entries = log_entries(log_output)
    assert [e["status"] for e in entries if e["logger"] == "ticketflow_ai.access"] == [
        200,
        401,
        405,
        404,
        500,
    ]
    [careless_entry] = [e for e in entries if e["logger"] == "tests.careless"]
    assert careless_entry["message"] == f"run token {REDACTED}, authorization {REDACTED}"
    [error_entry] = [e for e in entries if e["message"] == "Unhandled error"]
    assert f"the upstream refused the key {REDACTED}" in error_entry["exception"]


def test_a_secret_is_hidden_in_its_json_escaped_form_too(log_output: io.StringIO) -> None:
    secret = 'quote"and\\backslash-0123456789'
    register_secret(secret)

    logging.getLogger("tests").info("the value is %s", secret)

    output = log_output.getvalue()
    assert secret not in output
    assert json.dumps(secret)[1:-1] not in output
    assert log_entries(log_output)[0]["message"] == f"the value is {REDACTED}"


def test_an_unknown_bearer_credential_is_hidden(log_output: io.StringIO) -> None:
    logging.getLogger("tests").info("sent Authorization: Bearer abcdefgh12345678")

    assert log_entries(log_output)[0]["message"] == f"sent Authorization: Bearer {REDACTED}"


def test_short_values_are_not_treated_as_secrets(log_output: io.StringIO) -> None:
    register_secret("short")

    logging.getLogger("tests").info("a short word and a bearer token")

    assert log_entries(log_output)[0]["message"] == "a short word and a bearer token"


def test_extra_fields_and_exceptions_become_json_fields(log_output: io.StringIO) -> None:
    try:
        raise ValueError("bad value")
    except ValueError:
        logging.getLogger("tests").exception("failed", extra={"runId": 7})

    [entry] = log_entries(log_output)
    assert entry["runId"] == 7
    assert entry["level"] == "ERROR"
    assert "ValueError: bad value" in entry["exception"]
    assert "requestId" not in entry


@pytest.mark.usefixtures("restored_logging")
def test_configure_logging_sends_uvicorn_records_through_the_json_handler() -> None:
    output = io.StringIO()
    configure_logging("INFO", stream=output)
    logging.getLogger("uvicorn.error").info(
        "Started server process", extra={"color_message": "Started \u001b[36mserver\u001b[0m"}
    )
    logging.getLogger("ticketflow_ai").debug("below the level")

    [entry] = log_entries(output)
    assert (entry["logger"], entry["message"]) == ("uvicorn.error", "Started server process")
    assert "color_message" not in entry


@pytest.mark.usefixtures("restored_logging")
def test_configure_logging_keeps_only_the_warnings_of_http_clients() -> None:
    output = io.StringIO()
    configure_logging("DEBUG", stream=output)
    client = logging.getLogger("httpx2")
    client.info("HTTP Request: GET http://api/api/tickets?search=%s", QUERY_SECRET)
    client.warning("connection retried")

    assert QUERY_SECRET not in output.getvalue()
    assert [e["message"] for e in log_entries(output)] == ["connection retried"]


def _logger_settings() -> list[object]:
    root = logging.getLogger()
    return [
        (root.handlers[:], root.level),
        *(
            (logging.getLogger(n).handlers[:], logging.getLogger(n).propagate)
            for n in UVICORN_LOGGERS
        ),
        *(logging.getLogger(n).level for n in QUIET_LOGGERS),
    ]


def test_preserved_logging_puts_back_what_configure_logging_changes() -> None:
    before = _logger_settings()
    uvicorn_handler = logging.NullHandler()
    logging.getLogger("uvicorn").addHandler(uvicorn_handler)
    try:
        expected = _logger_settings()
        with preserved_logging():
            configure_logging("DEBUG", stream=io.StringIO())
            assert _logger_settings() != expected

        assert _logger_settings() == expected
    finally:
        logging.getLogger("uvicorn").removeHandler(uvicorn_handler)

    assert _logger_settings() == before
