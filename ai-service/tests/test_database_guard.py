"""The guard that keeps the database tests on a test database (tests/database.py)."""

import pytest

from .database import require_test_database


def test_a_test_database_is_accepted() -> None:
    require_test_database("ticketflow_test")


@pytest.mark.parametrize("name", ["ticketflow", "ticketflow_e2e", "postgres", "test"])
def test_any_other_database_is_refused(name: str) -> None:
    with pytest.raises(pytest.fail.Exception, match="must end with _test"):
        require_test_database(name)
