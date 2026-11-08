"""Talks to the Terraria Builder mod's command listener on 127.0.0.1.

Protocol: one JSON object per line each way.
    request:  {"id": 1, "cmd": "read_area", "args": {...}}
    response: {"id": 1, "ok": true, "result": ...}  or  {"id": 1, "ok": false, "error": "..."}
"""

from __future__ import annotations

import itertools
import json
import os
import socket
from typing import Any

HOST = "127.0.0.1"
PORT = int(os.environ.get("TERRARIA_BUILDER_PORT", "47821"))
TIMEOUT_SECONDS = 30.0

_ids = itertools.count(1)


class ModError(Exception):
    """The game couldn't be reached, or it refused the command."""


def call(cmd: str, args: dict[str, Any] | None = None) -> Any:
    """Send one command to the mod and return its result, or raise ModError."""
    request = {"id": next(_ids), "cmd": cmd, "args": args or {}}
    try:
        with socket.create_connection((HOST, PORT), timeout=TIMEOUT_SECONDS) as sock:
            sock.sendall((json.dumps(request) + "\n").encode("utf-8"))
            with sock.makefile("r", encoding="utf-8", newline="\n") as reader:
                line = reader.readline()
    except ConnectionRefusedError as e:
        raise ModError(
            "Can't reach Terraria. Make sure tModLoader is running with the Terraria Builder mod enabled."
        ) from e
    except TimeoutError as e:
        raise ModError("Terraria didn't answer in time. Is the game frozen or still loading?") from e
    except OSError as e:
        raise ModError(f"Lost the connection to Terraria: {e}") from e

    if not line:
        raise ModError("Terraria closed the connection without answering.")

    response = json.loads(line)
    if not response.get("ok"):
        raise ModError(response.get("error") or "unknown error from the game")
    return response.get("result")
