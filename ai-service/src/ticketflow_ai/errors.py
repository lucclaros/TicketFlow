"""Error answers as RFC 9457 problem details, with a `code` field as in the TicketFlow API.

They never repeat what the client sent: no `detail` taken from an exception, and no `input` in
validation errors, because a request may carry secrets.
"""

from collections.abc import Mapping
from http import HTTPStatus
from typing import Any

from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse
from starlette.exceptions import HTTPException

from .logs import request_id_var

PROBLEM_JSON = "application/problem+json"

_CODES = {404: "not_found", 405: "method_not_allowed"}


def problem_response(
    status: int,
    code: str,
    title: str,
    *,
    headers: Mapping[str, str] | None = None,
    **fields: Any,
) -> JSONResponse:
    """A problem details answer, with the request ID when there is one."""
    body: dict[str, Any] = {"type": "about:blank", "title": title, "status": status, "code": code}
    request_id = request_id_var.get()
    if request_id is not None:
        body["requestId"] = request_id
    body.update(fields)
    return JSONResponse(body, status_code=status, headers=headers, media_type=PROBLEM_JSON)


def _phrase(status: int) -> str:
    try:
        return HTTPStatus(status).phrase
    except ValueError:
        return "Error"


def add_exception_handlers(app: FastAPI) -> None:
    """Answer routing and validation errors with problem details."""

    @app.exception_handler(HTTPException)
    async def http_error(_: Request, error: HTTPException) -> JSONResponse:
        status = error.status_code
        return problem_response(
            status, _CODES.get(status, "http_error"), _phrase(status), headers=error.headers
        )

    @app.exception_handler(RequestValidationError)
    async def validation_error(_: Request, error: RequestValidationError) -> JSONResponse:
        errors = [
            {"loc": list(item["loc"]), "msg": item["msg"], "type": item["type"]}
            for item in error.errors()
        ]
        return problem_response(
            422, "validation_failed", "The request is not valid.", errors=errors
        )
