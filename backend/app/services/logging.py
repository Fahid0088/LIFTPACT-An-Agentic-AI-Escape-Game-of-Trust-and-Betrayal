"""Research log: one JSON line per backend call in <LOG_DIR>/calls_<YYYY-MM-DD>.jsonl.

Logged: requestId, sessionId, runId, agentId, endpoint, condition, provider, model, promptVersion, promptHash,
temperature (requested and actually sent), tokens, latency, cost estimate, validation result (ok / repair /
fallback) and the reasons. With LOG_PROMPTS=true (experiments only) also the full prompt and response text.
API keys are never passed to this module; every string is still scrubbed for key-like patterns as a safety net.
"""
from __future__ import annotations

import datetime as _dt
import json
import os
import re
import threading
from typing import Any, Dict

_KEY_PATTERNS = re.compile(r"(sk-ant-[A-Za-z0-9_\-]{8,}|sk-(proj-)?[A-Za-z0-9_\-]{16,}|Bearer\s+[A-Za-z0-9_\-\.]{16,})")


def scrub(value: Any) -> Any:
    if isinstance(value, str):
        return _KEY_PATTERNS.sub("[REDACTED]", value)
    if isinstance(value, dict):
        return {k: scrub(v) for k, v in value.items()}
    if isinstance(value, list):
        return [scrub(v) for v in value]
    return value


class CallLogger:
    def __init__(self, log_dir: str, log_prompts: bool):
        self.log_dir = log_dir
        self.log_prompts = log_prompts
        self._lock = threading.Lock()

    def path(self) -> str:
        day = _dt.datetime.now(_dt.timezone.utc).strftime("%Y-%m-%d")
        return os.path.join(self.log_dir, f"calls_{day}.jsonl")

    def write(self, record: Dict[str, Any], prompt: str = "", response: str = "") -> None:
        record = dict(record)
        record["ts"] = _dt.datetime.now(_dt.timezone.utc).isoformat(timespec="milliseconds")
        if self.log_prompts:
            record["prompt"] = prompt
            record["response"] = response
        line = json.dumps(scrub(record), ensure_ascii=False, sort_keys=True)
        try:
            with self._lock:
                os.makedirs(self.log_dir, exist_ok=True)
                with open(self.path(), "a", encoding="utf-8") as f:
                    f.write(line + "\n")
        except OSError:
            pass  # logging must never break a request (read-only container file systems)
