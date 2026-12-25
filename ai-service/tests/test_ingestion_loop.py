import asyncio
import signal
import sys
import threading
import time

import pytest

from ticketflow_ai.ingestion.loop import run_with_database


def test_the_loop_is_a_selector_loop_and_the_result_comes_back() -> None:
    async def main() -> bool:
        return isinstance(asyncio.get_running_loop(), asyncio.SelectorEventLoop)

    assert run_with_database(main()) is True


@pytest.mark.skipif(
    sys.platform != "win32",
    reason="The timer that wakes the loop is for Windows. Elsewhere, a signal raised in a thread "
    "does not wake the main one, although Ctrl+C does (R-009-3).",
)
def test_ctrl_c_stops_a_loop_that_is_waiting() -> None:
    timer = threading.Timer(0.3, signal.raise_signal, (signal.SIGINT,))
    started = time.monotonic()
    timer.start()

    with pytest.raises(KeyboardInterrupt):
        run_with_database(asyncio.sleep(20))

    assert time.monotonic() - started < 10
