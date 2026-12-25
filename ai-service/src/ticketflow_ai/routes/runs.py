"""POST /v1/runs: the TicketFlow API's dispatcher sends a run and waits for its outcome (AD-11)."""

import asyncio
import logging
from typing import Annotated

from fastapi import APIRouter, Header, Security

from ..analyze import analyze
from ..answer import answer
from ..api_client import TicketFlowApi
from ..runs import (
    AnalyzeRequest,
    ErrorCode,
    RunAnswer,
    RunError,
    RunRequest,
    Trace,
    TriageRequest,
)
from ..security import SERVICE_PREFIX
from ..triage import Triage, triage
from .dependencies import ServicesDep
from .service import SERVICE_KEY_SCHEME

logger = logging.getLogger("ticketflow_ai.runs")

router = APIRouter(
    prefix=SERVICE_PREFIX, tags=["runs"], dependencies=[Security(SERVICE_KEY_SCHEME)]
)


@router.post("/runs")
async def run(
    body: RunRequest,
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
    request = body.root
    trace = Trace()
    triaged: Triage | None = None
    fields = {"runId": str(request.run_id), "kind": request.kind}
    try:
        # Past the limit, the call in progress is cancelled, which also stops the model.
        async with asyncio.timeout(request.time_limit_seconds):
            if isinstance(request, AnalyzeRequest):
                api = TicketFlowApi(services.api, x_run_token)
                result = await analyze(request, api, services.retriever, services.chat, trace)
            elif isinstance(request, TriageRequest):
                api = TicketFlowApi(services.api, x_run_token)
                triaged = await triage(request, api, services.retriever, services.chat, trace)
                result = triaged.result
            else:
                result = await answer(request, services.retriever, services.chat, trace)
    except RunError as failure:
        return _failed(failure.code, trace, fields)
    except TimeoutError:
        return _failed("timeout", trace, fields)

    logger.info("Run succeeded", extra=fields)
    return RunAnswer(
        status="succeeded",
        result=result,
        error_code=None,
        steps=trace.steps,
        llm_calls=trace.calls,
        ticket_version=triaged.ticket_version if triaged else None,
        proposals=triaged.toolbox.proposals if triaged else [],
    )


def _failed(code: ErrorCode, trace: Trace, fields: dict[str, str]) -> RunAnswer:
    logger.info("Run failed", extra={**fields, "errorCode": code})
    return RunAnswer(
        status="failed", result=None, error_code=code, steps=trace.steps, llm_calls=trace.calls
    )
