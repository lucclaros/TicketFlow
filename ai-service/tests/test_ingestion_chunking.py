from ticketflow_ai.ingestion.chunking import (
    MAX_CHARACTERS,
    OVERLAP_CHARACTERS,
    PAGE_SEPARATOR,
    TARGET_CHARACTERS,
    chunk,
)
from ticketflow_ai.ingestion.extract import Extracted, FileFormat, Page


def markdown(text: str) -> Extracted:
    return Extracted(FileFormat.MARKDOWN, (Page(None, text),))


def paragraphs(count: int, length: int = 300) -> str:
    return "\n\n".join(f"Paragraph {index} " + "word " * (length // 5) for index in range(count))


def test_markdown_splits_at_headings_and_keeps_their_path() -> None:
    text = (
        "Intro line.\n\n# Accounts\n\nAbout accounts.\n\n## Reset a password\n\nSteps here.\n\n"
        "## Unlock\n\nMore steps.\n\n# Network\n\nVPN notes."
    )

    chunked = chunk(markdown(text))

    assert [(piece.heading, piece.text) for piece in chunked.chunks] == [
        (None, "Intro line."),
        ("Accounts", "# Accounts\n\nAbout accounts."),
        ("Accounts > Reset a password", "## Reset a password\n\nSteps here."),
        ("Accounts > Unlock", "## Unlock\n\nMore steps."),
        ("Network", "# Network\n\nVPN notes."),
    ]


def test_a_heading_inside_a_code_fence_is_text() -> None:
    text = "# Script\n\n```bash\n# not a heading\necho hi\n```"

    chunked = chunk(markdown(text))

    assert [piece.heading for piece in chunked.chunks] == ["Script"]


def test_a_heading_with_nothing_under_it_makes_no_chunk() -> None:
    chunked = chunk(markdown("# Accounts\n## Reset\n\nSteps."))

    assert [(piece.heading, piece.text) for piece in chunked.chunks] == [
        ("Accounts > Reset", "## Reset\n\nSteps.")
    ]


def test_long_text_splits_at_paragraphs_with_overlap_and_offsets_that_match() -> None:
    text = paragraphs(12)

    chunked = chunk(Extracted(FileFormat.TEXT, (Page(None, text),)))

    assert len(chunked.chunks) > 2
    for piece in chunked.chunks:
        assert len(piece.text) <= TARGET_CHARACTERS
        assert chunked.text[piece.start : piece.end] == piece.text
        assert piece.text == piece.text.strip()
    for before, after in zip(chunked.chunks, chunked.chunks[1:], strict=False):
        assert before.end - OVERLAP_CHARACTERS <= after.start < before.end


def test_one_long_word_is_cut_at_the_maximum() -> None:
    text = "x" * (3 * MAX_CHARACTERS)

    chunked = chunk(Extracted(FileFormat.TEXT, (Page(None, text),)))

    assert [len(piece.text) for piece in chunked.chunks] == [MAX_CHARACTERS] * 3
    assert "".join(piece.text for piece in chunked.chunks) == text


def test_a_part_just_over_the_target_without_a_break_stays_within_it() -> None:
    text = "y" * (TARGET_CHARACTERS + 100)

    chunked = chunk(Extracted(FileFormat.TEXT, (Page(None, text),)))

    assert [(piece.start, piece.end) for piece in chunked.chunks] == [(0, len(text))]


def test_pdf_pages_are_parts_of_their_own_with_offsets_into_the_whole_text() -> None:
    pages = (Page(1, "First page."), Page(2, ""), Page(3, "Third page."))

    chunked = chunk(Extracted(FileFormat.PDF, pages))

    assert chunked.text == PAGE_SEPARATOR.join(page.text for page in pages)
    assert [(piece.page, piece.text) for piece in chunked.chunks] == [
        (1, "First page."),
        (3, "Third page."),
    ]
    for piece in chunked.chunks:
        assert chunked.text[piece.start : piece.end] == piece.text
