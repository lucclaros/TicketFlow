"""The AI role's connection pool (AD-03), for the service and for the ingestion worker."""

from typing import Any
from urllib.parse import unquote, urlsplit

import asyncpg

from .logs import register_secret


async def open_pool(
    database_url: str, *, max_size: int, command_timeout: float | None = None
) -> Any:
    """A pool that opens its connections when they are first needed, so the database may be down
    now. The password in the URL, if there is one, never reaches the logs."""
    password = urlsplit(database_url).password
    if password:
        # Both forms: the URL's, percent-encoded, and the one the server receives.
        register_secret(password)
        register_secret(unquote(password))
    return await asyncpg.create_pool(
        database_url, min_size=0, max_size=max_size, command_timeout=command_timeout
    )
