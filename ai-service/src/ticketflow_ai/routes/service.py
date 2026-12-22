"""Endpoints for the TicketFlow API, under /v1.

ServiceKeyMiddleware checks the service key before routing. The scheme declared here only documents
it in the OpenAPI schema.
"""

from typing import Literal

from fastapi import APIRouter, Security
from fastapi.security import HTTPBearer
from pydantic import BaseModel

from ..security import SERVICE_PREFIX

_documented_scheme = HTTPBearer(
    auto_error=False,
    scheme_name="ServiceKey",
    description="The service key, which the TicketFlow API sends.",
)

router = APIRouter(
    prefix=SERVICE_PREFIX, tags=["service"], dependencies=[Security(_documented_scheme)]
)


class Ping(BaseModel):
    status: Literal["ok"]


@router.get("/ping")
def ping() -> Ping:
    """Answers only to a valid key: the API uses it to tell a wrong key from a stopped service."""
    return Ping(status="ok")
