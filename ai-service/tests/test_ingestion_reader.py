import asyncio
import os
import time
from multiprocessing.connection import Connection

import pytest

from ticketflow_ai.ingestion import reader
from ticketflow_ai.ingestion.extract import ExtractionError
from ticketflow_ai.ingestion.reader import TOO_SLOW, UNREADABLE, read_file, run_in_child

from .pdfs import make_pdf


def test_a_file_is_read_and_chunked_in_a_child_process() -> None:
    chunked = asyncio.run(read_file(b"# Reset\n\nOpen the portal.", "text/markdown"))

    assert [(piece.heading, piece.text) for piece in chunked.chunks] == [
        ("Reset", "# Reset\n\nOpen the portal.")
    ]


def test_a_pdf_keeps_its_page_numbers_through_the_child_process() -> None:
    chunked = asyncio.run(read_file(make_pdf(["First page", "Second page"]), "application/pdf"))

    assert [piece.page for piece in chunked.chunks] == [1, 2]


def test_the_reason_a_child_refuses_a_file_comes_back() -> None:
    with pytest.raises(ExtractionError) as raised:
        asyncio.run(read_file(b"<html></html>", "text/html"))

    assert raised.value.reason.startswith("The file's type is not supported")


def _exit_without_an_answer(connection: Connection) -> None:
    os._exit(3)


def _never_answer(connection: Connection) -> None:
    time.sleep(60)


def test_a_child_that_ends_without_an_answer_makes_the_file_unreadable() -> None:
    with pytest.raises(ExtractionError) as raised:
        asyncio.run(run_in_child(_exit_without_an_answer, (), timeout=30))

    assert raised.value.reason == UNREADABLE


def test_a_child_that_takes_too_long_is_stopped() -> None:
    started = time.monotonic()

    with pytest.raises(ExtractionError) as raised:
        asyncio.run(run_in_child(_never_answer, (), timeout=1))

    assert raised.value.reason == TOO_SLOW
    assert time.monotonic() - started < 20


class _Recorder:
    def __init__(self) -> None:
        self.sent: list[object] = []
        self.closed = False

    def send(self, value: object) -> None:
        self.sent.append(value)

    def close(self) -> None:
        self.closed = True


def test_any_other_error_in_the_child_goes_back_by_its_type_only(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    def broken(_: object) -> object:
        raise RuntimeError("A sentence from the file")

    monkeypatch.setattr(reader, "chunk", broken)
    connection = _Recorder()

    reader._read(connection, b"Some text.", "text/plain")  # type: ignore[arg-type]

    assert connection.sent == [("failed", "RuntimeError")]
    assert connection.closed
