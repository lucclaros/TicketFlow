from fastapi.testclient import TestClient

from ticketflow_ai import __version__
from ticketflow_ai.app import create_app

from .support import make_settings


def test_health_reports_the_version_and_the_providers(client: TestClient) -> None:
    response = client.get("/health")

    assert response.status_code == 200
    assert response.json() == {
        "status": "ok",
        "version": __version__,
        "providers": {"chat": "fake", "embedding": "fake"},
    }


def test_health_reports_the_configured_providers() -> None:
    app = create_app(make_settings(chat_provider="ollama", embedding_provider="ollama"))

    with TestClient(app) as client:
        providers = client.get("/health").json()["providers"]

    assert providers == {"chat": "ollama", "embedding": "ollama"}


def test_the_api_documents_are_off_by_default(client: TestClient) -> None:
    assert client.get("/openapi.json").status_code == 404
    assert client.get("/docs").status_code == 404


def test_the_api_documents_can_be_turned_on_and_show_the_service_key() -> None:
    with TestClient(create_app(make_settings(docs_enabled=True))) as client:
        assert client.get("/docs").status_code == 200
        schema = client.get("/openapi.json").json()

    assert schema["components"]["securitySchemes"]["ServiceKey"]["scheme"] == "bearer"
    assert schema["paths"]["/v1/ping"]["get"]["security"] == [{"ServiceKey": []}]
    assert "security" not in schema["paths"]["/health"]["get"]
