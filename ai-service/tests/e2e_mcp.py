"""An MCP client for the end-to-end journey: `python -m tests.e2e_mcp <text of a ticket's title>`.

It starts the real MCP server as a desktop client would, with the token of its environment, and
prints what it read as JSON, or the error of the first call.
"""

import asyncio
import json
import os
import sys
from typing import Any

from mcp import Client, StdioServerParameters


async def read(text: str) -> dict[str, Any]:
    server = StdioServerParameters(
        command=sys.executable, args=["-m", "ticketflow_ai.mcp_server"], env=dict(os.environ)
    )
    async with Client(server, read_timeout_seconds=60) as client:
        found = await client.call_tool("search_tickets", {"text": text})
        if found.is_error:
            return {"error": found.model_dump(mode="json")["content"][0]["text"]}
        tickets: dict[str, Any] = found.structured_content or {}
        ticket_id = tickets["items"][0]["id"]
        answers = {"search_tickets": tickets}
        for tool, arguments in (
            ("get_ticket", {"ticket_id": ticket_id}),
            ("find_similar_tickets", {"ticket_id": ticket_id}),
            ("search_knowledge_base", {"question": text}),
            ("list_ticket_options", {}),
        ):
            result = await client.call_tool(tool, arguments)
            if result.is_error:
                raise RuntimeError(f"{tool} failed")
            answers[tool] = result.structured_content or {}
        return answers


if __name__ == "__main__":
    sys.stdout.write(json.dumps(asyncio.run(read(sys.argv[1]))))
