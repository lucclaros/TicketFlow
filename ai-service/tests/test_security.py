import hashlib
import hmac

import pytest
from fastapi import WebSocket
from fastapi.testclient import TestClient
from starlette.websockets import WebSocketDisconnect

from ticketflow_ai.app import create_app
from ticketflow_ai.security import POLICY_VIOLATION, is_service_path, key_matches

from .support import AUTHORIZATION, SERVICE_KEY, WRONG_KEY, make_settings

WITHOUT_THE_KEY = {
    "no header": {},
    "wrong key": {"Authorization": f"Bearer {WRONG_KEY}"},
    "key one character short": {"Authorization": f"Bearer {SERVICE_KEY[:-1]}"},
    "key with an extra character": {"Authorization": f"Bearer {SERVICE_KEY}x"},
    "key without a scheme": {"Authorization": SERVICE_KEY},
    "basic scheme": {"Authorization": f"Basic {SERVICE_KEY}"},
    "scheme only": {"Authorization": "Bearer"},
    "key in another header": {"X-Service-Key": SERVICE_KEY},
}


@pytest.mark.parametrize("path", ["/v1/ping", "/v1/not-a-route", "/v1", "/v1/"])
@pytest.mark.parametrize("headers", WITHOUT_THE_KEY.values(), ids=WITHOUT_THE_KEY.keys())
def test_v1_answers_401_without_the_right_key(
    client: TestClient, path: str, headers: dict[str, str]
) -> None:
    response = client.get(path, headers=headers)

    assert response.status_code == 401
    assert response.headers["content-type"] == "application/problem+json"
    assert response.headers["www-authenticate"] == "Bearer"
    assert response.json() == {
        "type": "about:blank",
        "title": "A valid service key is required.",
        "status": 401,
        "code": "service_key_required",
        "requestId": response.headers["x-request-id"],
    }


def test_the_key_opens_v1(client: TestClient) -> None:
    response = client.get("/v1/ping", headers=AUTHORIZATION)

    assert response.status_code == 200
    assert response.json() == {"status": "ok"}


def test_the_scheme_name_is_case_insensitive(client: TestClient) -> None:
    response = client.get("/v1/ping", headers={"Authorization": f"bearer {SERVICE_KEY}"})

    assert response.status_code == 200


def test_with_the_key_an_unknown_path_is_not_found(client: TestClient) -> None:
    response = client.get("/v1/not-a-route", headers=AUTHORIZATION)

    assert response.status_code == 404
    assert response.json()["code"] == "not_found"


def test_a_route_added_later_under_v1_is_protected_too() -> None:
    app = create_app(make_settings())
    app.add_api_route("/v1/added-later", lambda: {"status": "ok"})

    with TestClient(app) as client:
        assert client.get("/v1/added-later").status_code == 401
        assert client.get("/v1/added-later", headers=AUTHORIZATION).status_code == 200


async def _echo(websocket: WebSocket) -> None:
    await websocket.accept()
    await websocket.send_text("open")
    await websocket.close()


@pytest.mark.parametrize(
    "headers",
    [
        {},
        {"Authorization": f"Bearer {WRONG_KEY}"},
        {"Authorization": SERVICE_KEY},
        {"X-Service-Key": SERVICE_KEY},
    ],
)
@pytest.mark.parametrize("path", ["/v1/socket", "/v1/unknown-socket"])
def test_a_websocket_under_v1_is_closed_before_it_opens_without_the_key(
    headers: dict[str, str], path: str
) -> None:
    app = create_app(make_settings())
    app.add_api_websocket_route("/v1/socket", _echo)
    with (
        TestClient(app) as client,
        pytest.raises(WebSocketDisconnect) as refused,
        client.websocket_connect(path, headers=headers),
    ):
        pytest.fail("The connection was accepted without the key.")

    assert refused.value.code == POLICY_VIOLATION


def test_the_key_opens_a_websocket_under_v1() -> None:
    app = create_app(make_settings())
    app.add_api_websocket_route("/v1/socket", _echo)
    with (
        TestClient(app) as client,
        client.websocket_connect("/v1/socket", headers=AUTHORIZATION) as socket,
    ):
        assert socket.receive_text() == "open"


def test_health_needs_no_key(client: TestClient) -> None:
    assert client.get("/health").status_code == 200


@pytest.mark.parametrize(
    ("path", "expected"),
    [
        ("/v1", True),
        ("/v1/", True),
        ("/v1/ping", True),
        ("/v1/runs/42", True),
        ("/health", False),
        ("/v10/ping", False),
        ("/v1x", False),
        ("/api/v1/ping", False),
    ],
)
def test_is_service_path(path: str, expected: bool) -> None:
    assert is_service_path(path) is expected


def test_key_matches() -> None:
    digest = hashlib.sha256(SERVICE_KEY.encode()).digest()

    assert key_matches(SERVICE_KEY, digest)
    assert not key_matches(WRONG_KEY, digest)
    assert not key_matches(SERVICE_KEY + "x", digest)
    assert not key_matches("", digest)


def test_keys_are_compared_as_digests_of_one_length(
    client: TestClient, monkeypatch: pytest.MonkeyPatch
) -> None:
    compared: list[tuple[int, int]] = []
    compare_digest = hmac.compare_digest

    def spy(a: bytes, b: bytes) -> bool:
        compared.append((len(a), len(b)))
        return compare_digest(a, b)

    monkeypatch.setattr(hmac, "compare_digest", spy)

    client.get("/v1/ping", headers={"Authorization": "Bearer short"})
    client.get("/v1/ping", headers={"Authorization": f"Bearer {'x' * 500}"})
    client.get("/v1/ping", headers=AUTHORIZATION)

    # hmac.compare_digest takes the same time for any two inputs of one length.
    assert compared == [(32, 32)] * 3
