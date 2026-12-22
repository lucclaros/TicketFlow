"""Reads an uploaded file into chunks in a child process.

The parser is the part of the worker that meets the uploaded bytes. A file that makes it hang, or
take all the memory, then stops the child process, not the worker: the job fails with a fixed
reason, and the worker goes on with the next one."""

import asyncio
import logging
import multiprocessing
from collections.abc import Callable
from multiprocessing.connection import Connection

from .chunking import ChunkedDocument, chunk
from .extract import ExtractionError, extract

log = logging.getLogger("ticketflow_ai.ingestion")

READ_TIMEOUT_SECONDS = 120.0
"""Far longer than the largest file takes: a text PDF of 300 pages is read in seconds."""

TOO_SLOW = "Reading the file took too long."
UNREADABLE = "The file could not be read."

# A fresh interpreter on every platform: no state of the worker's goes with the file.
_context = multiprocessing.get_context("spawn")


def _read(connection: Connection, content: bytes, content_type: str) -> None:
    """The child's work. It sends back the chunks or the fixed reason; any other error only by its
    type's name, since its message might quote the file."""
    try:
        result: tuple[str, object]
        try:
            result = ("chunks", chunk(extract(content, content_type)))
        except ExtractionError as error:
            result = ("refused", error.reason)
        except Exception as error:
            result = ("failed", type(error).__name__)
        connection.send(result)
    finally:
        connection.close()


async def read_file(
    content: bytes, content_type: str, *, timeout: float = READ_TIMEOUT_SECONDS
) -> ChunkedDocument:
    """The file's text and chunks. Raises ExtractionError, with a fixed reason, for a file that
    cannot be used."""
    kind, value = await run_in_child(_read, (content, content_type), timeout=timeout)
    if kind == "chunks" and isinstance(value, ChunkedDocument):
        return value
    if kind == "refused" and isinstance(value, str):
        raise ExtractionError(value)
    log.warning("The file's reader failed", extra={"error": str(value)})
    raise ExtractionError(UNREADABLE)


async def run_in_child(
    target: Callable[..., None], args: tuple[object, ...], *, timeout: float
) -> tuple[str, object]:
    """What `target(connection, *args)` sends back from a child process, which is stopped after
    `timeout` seconds. Raises ExtractionError if it gives no answer in time."""
    receiver, sender = _context.Pipe(duplex=False)
    child = _context.Process(target=target, args=(sender, *args), daemon=True)
    child.start()
    sender.close()
    try:
        if not await asyncio.to_thread(receiver.poll, timeout):
            raise ExtractionError(TOO_SLOW)
        answer = await asyncio.to_thread(receiver.recv)
    except (EOFError, OSError):
        # The child ended without an answer: it crashed, or ran out of memory.
        raise ExtractionError(UNREADABLE) from None
    finally:
        receiver.close()
        if child.is_alive():
            child.kill()
        await asyncio.to_thread(child.join)

    if isinstance(answer, tuple) and len(answer) == 2 and isinstance(answer[0], str):
        return answer[0], answer[1]
    raise ExtractionError(UNREADABLE)
