"""POST /v1/runs: the TicketFlow API's dispatcher sends a run and waits for its outcome (AD-11)."""

import logging
from typing import Annotated

from fastapi import APIRouter, Header, Security

from ..analyze import analyze
from ..api_client import TicketFlowApi
from ..runs import RunAnswer, RunError, RunRequest, Trace
from ..security import SERVICE_PREFIX
from .dependencies import ServicesDep
from .service import SERVICE_KEY_SCHEME

logger = logging.getLogger("ticketflow_ai.runs")

router = APIRouter(
    prefix=SERVICE_PREFIX, tags=["runs"], dependencies=[Security(SERVICE_KEY_SCHEME)]
)


@router.post("/runs")
async def run(
    request: RunRequest,
    x_run_token: Annotated[
        str,
        Header(
            min_length=1,
            description="The run's delegated token. The run reads the TicketFlow API with it, as "
            "the person who started the run (AD-02).",
        ),
    ],
    services: ServicesDep,
) -> RunAnswer:
    """Runs one run. A run that fails is answered with 200 too: its status, error code and trace
    say how far it got."""
    trace = Trace()
    api = TicketFlowApi(services.api, x_run_token)
    fields = {"runId": str(request.run_id), "kind": request.kind}
    try:
        result = await analyze(request, api, services.chat, trace)
    except RunError as failure:
        logger.info("Run failed", extra={**fields, "errorCode": failure.code})
        return RunAnswer(
            status="failed",
            result=None,
            error_code=failure.code,
            steps=trace.steps,
            llm_calls=trace.calls,
        )

    logger.info("Run succeeded", extra=fields)
    return RunAnswer(
        status="succeeded", result=result, error_code=None, steps=trace.steps, llm_calls=trace.calls
    )
