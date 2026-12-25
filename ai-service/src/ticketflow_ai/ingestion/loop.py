"""The event loop of code that uses asyncpg: the worker, and the database tests.

On Windows, closing an asyncpg connection on the default (proactor) loop can fail with WinError 1236
(D-018 rule 6). The selector loop, which is already the default elsewhere, does not have the
problem."""

import asyncio
import sys
from collections.abc import Coroutine
from typing import Any

WAKE_SECONDS = 0.5


def run_with_database[T](main: Coroutine[Any, Any, T]) -> T:
    """asyncio.run, on the selector loop."""
    if sys.platform == "win32":
        return asyncio.run(_interruptible(main), loop_factory=asyncio.SelectorEventLoop)
    return asyncio.run(main)


async def _interruptible[T](main: Coroutine[Any, Any, T]) -> T:
    """On Windows, Ctrl+C does not wake a selector loop that is waiting, and the worker can wait for
    minutes. A short timer wakes it, so Ctrl+C is noticed at once."""

    async def wake() -> None:
        while True:
            await asyncio.sleep(WAKE_SECONDS)

    timer = asyncio.create_task(wake())
    try:
        return await main
    finally:
        timer.cancel()
