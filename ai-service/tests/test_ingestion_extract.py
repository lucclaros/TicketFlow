import io

import pytest
from pypdf import PdfWriter

from ticketflow_ai.ingestion.extract import (
    MAX_PDF_PAGES,
    MAX_TEXT_CHARACTERS,
    ExtractionError,
    FileFormat,
    Page,
    extract,
)
from ticketflow_ai.ingestion.text import text_hash

from .pdfs import make_pdf


def test_markdown_and_text_are_decoded_and_normalized() -> None:
    markdown = extract("\ufeff# Reset\r\n\r\nSteps.\r\n".encode(), "text/markdown")
    text = extract(b"Plain text.\n", "text/plain; charset=utf-8")

    assert markdown.format is FileFormat.MARKDOWN
    assert markdown.pages == (Page(None, "# Reset\n\nSteps."),)
    assert (text.format, text.pages) == (FileFormat.TEXT, (Page(None, "Plain text."),))


def test_a_pdf_keeps_its_page_numbers() -> None:
    pdf = make_pdf(["Reset a password", "Unlock an account\nCall the help desk", ""])

    extracted = extract(pdf, "application/pdf")

    assert extracted.format is FileFormat.PDF
    assert [page.number for page in extracted.pages] == [1, 2, 3]
    assert "Reset a password" in extracted.pages[0].text
    assert "Call the help desk" in extracted.pages[1].text
    assert extracted.pages[2].text == ""


def test_a_pdf_whose_character_map_gives_surrogates_still_gives_utf8_text() -> None:
    # A lone surrogate, as in R-008-2, and a pair split in two characters.
    lone = extract(make_pdf(["ABBA"], to_unicode={"A": "D800"}), "application/pdf")
    split = extract(make_pdf(["AB"], to_unicode={"A": "D83D", "B": "DE00"}), "application/pdf")

    assert lone.pages[0].text == "\ufffdBB\ufffd"
    assert split.pages[0].text == "\U0001f600"
    assert len(text_hash(lone.pages[0].text)) == 32


@pytest.mark.parametrize(
    ("content", "content_type", "reason"),
    [
        (b"<html></html>", "text/html", "The file's type is not supported"),
        (b"\xff\xfe\x00bad", "text/plain", "The file is not UTF-8 text."),
        (b"  \n\n\t ", "text/markdown", "The file has no text."),
        (make_pdf([""]), "application/pdf", "The file has no text."),
        (b"%PDF-1.4\nnot really a PDF", "application/pdf", "The PDF could not be read."),
        (b"x" * (MAX_TEXT_CHARACTERS + 1), "text/plain", "The text is longer than"),
    ],
    ids=["type", "encoding", "blank", "blank PDF", "broken PDF", "too long"],
)
def test_a_file_that_cannot_be_used_gets_a_fixed_reason(
    content: bytes, content_type: str, reason: str
) -> None:
    with pytest.raises(ExtractionError) as raised:
        extract(content, content_type)

    assert raised.value.reason.startswith(reason)


def test_the_reason_never_quotes_the_file() -> None:
    with pytest.raises(ExtractionError) as raised:
        extract(b"%PDF-1.4\n1 0 obj << /Secret (do-not-echo) >> endobj", "application/pdf")

    assert "do-not-echo" not in raised.value.reason


def test_an_encrypted_pdf_is_refused() -> None:
    writer = PdfWriter()
    writer.add_blank_page(612, 792)
    writer.encrypt("password", algorithm="RC4-128")
    buffer = io.BytesIO()
    writer.write(buffer)

    with pytest.raises(ExtractionError) as raised:
        extract(buffer.getvalue(), "application/pdf")

    assert raised.value.reason == "The PDF is encrypted."


def test_a_pdf_with_too_many_pages_is_refused() -> None:
    writer = PdfWriter()
    for _ in range(MAX_PDF_PAGES + 1):
        writer.add_blank_page(612, 792)
    buffer = io.BytesIO()
    writer.write(buffer)

    with pytest.raises(ExtractionError) as raised:
        extract(buffer.getvalue(), "application/pdf")

    assert raised.value.reason == f"The PDF has more than {MAX_PDF_PAGES} pages."
