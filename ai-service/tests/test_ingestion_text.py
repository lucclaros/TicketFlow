from ticketflow_ai.ingestion.text import normalize, text_hash


def test_normalizing_unifies_line_breaks_spaces_and_blank_lines() -> None:
    raw = "  Title\r\n\r\n\r\n\r\nFirst line   \r\nSecond\tline\x00\u2028Third\x0c\n\n\n"

    assert normalize(raw) == "Title\n\nFirst line\nSecond line\nThird"


def test_normalizing_composes_accented_letters() -> None:
    assert normalize("Cafe\u0301") == "Caf\u00e9"


def test_normalizing_joins_split_surrogate_pairs_and_replaces_lone_surrogates() -> None:
    # pypdf keeps the surrogates a PDF's character map gives, and UTF-8 cannot encode them.
    assert normalize("\ud83d\ude00 Done") == "\U0001f600 Done"
    assert normalize("A\udc00B\ud800") == "A\ufffdB\ufffd"
    assert len(text_hash(normalize("\ud800"))) == 32


def test_the_same_text_with_other_line_endings_and_spacing_has_the_same_hash() -> None:
    assert text_hash(normalize("Reset a password\r\n\r\n\r\nSteps:  \r\n")) == text_hash(
        normalize("Reset a password\n\nSteps:")
    )
    assert len(text_hash("A")) == 32
    assert text_hash("A") != text_hash("B")
