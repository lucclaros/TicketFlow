from fastapi.testclient import TestClient

from ticketflow_ai.app import create_app

from .support import AUTHORIZATION, make_settings


def test_an_unknown_path_is_a_404_problem(client: TestClient) -> None:
    response = client.get("/not-a-route")

    assert response.status_code == 404
    assert response.headers["content-type"] == "application/problem+json"
    assert response.json() == {
        "type": "about:blank",
        "title": "Not Found",
        "status": 404,
        "code": "not_found",
        "requestId": response.headers["x-request-id"],
    }


def test_a_wrong_method_is_a_405_problem_that_lists_the_allowed_ones(client: TestClient) -> None:
    response = client.post("/v1/ping", headers=AUTHORIZATION)

    assert response.status_code == 405
    assert response.json()["code"] == "method_not_allowed"
    assert response.headers["allow"] == "GET"


def test_a_validation_error_does_not_repeat_the_input() -> None:
    app = create_app(make_settings())

    @app.get("/v1/test/items/{number}")
    def item(number: int) -> dict[str, int]:
        return {"number": number}

    sent = "not-a-number-but-a-secret-0123456789"
    with TestClient(app) as client:
        response = client.get(f"/v1/test/items/{sent}", headers=AUTHORIZATION)

    assert response.status_code == 422
    body = response.json()
    assert body["code"] == "validation_failed"
    assert body["errors"] == [
        {
            "loc": ["path", "number"],
            "msg": "Input should be a valid integer, unable to parse string as an integer",
            "type": "int_parsing",
        }
    ]
    assert sent not in response.text


def test_an_unhandled_error_is_a_500_problem_without_its_details() -> None:
    app = create_app(make_settings())

    @app.get("/v1/test/failure")
    def failure() -> None:
        raise RuntimeError("internal detail 0123456789")

    with TestClient(app) as client:
        response = client.get("/v1/test/failure", headers=AUTHORIZATION)

    assert response.status_code == 500
    assert response.headers["content-type"] == "application/problem+json"
    assert response.json() == {
        "type": "about:blank",
        "title": "The AI service could not handle the request.",
        "status": 500,
        "code": "internal_error",
        "requestId": response.headers["x-request-id"],
    }
    assert "internal detail" not in response.text
