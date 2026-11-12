"""Budget, rate limiting, cache and metrics: everything that keeps a public deployment cheap and observable."""
from __future__ import annotations

import datetime as _dt
import hashlib
import json
import sqlite3
import threading
import time
from collections import OrderedDict, defaultdict, deque
from typing import Any, Deque, Dict, Optional, Tuple

from ..config import Settings


class Budget:
    """Separate daily USD caps for gameplay and experiments, plus the kill switch."""

    def __init__(self, settings: Settings):
        self.settings = settings
        self._spent: Dict[Tuple[str, str], float] = defaultdict(float)
        self._lock = threading.Lock()

    @staticmethod
    def _today() -> str:
        return _dt.datetime.now(_dt.timezone.utc).strftime("%Y-%m-%d")

    def cap(self, run_kind: str) -> float:
        return self.settings.budget_experiment_usd if run_kind == "experiment" else self.settings.budget_gameplay_usd

    def blocked(self, run_kind: str) -> Optional[str]:
        if self.settings.kill_switch:
            return "kill_switch"
        if self.spent(run_kind) >= self.cap(run_kind):
            return "daily_budget"
        return None

    def spent(self, run_kind: str) -> float:
        return self._spent[(self._today(), run_kind)]

    def add(self, run_kind: str, usd: float) -> None:
        with self._lock:
            self._spent[(self._today(), run_kind)] += usd


class RateLimiter:
    """Sliding one-minute window per session."""

    def __init__(self, per_minute: int):
        self.per_minute = per_minute
        self._calls: Dict[str, Deque[float]] = defaultdict(deque)
        self._lock = threading.Lock()

    def allow(self, session_id: str, now: Optional[float] = None) -> bool:
        if self.per_minute <= 0:
            return True
        now = time.monotonic() if now is None else now
        with self._lock:
            q = self._calls[session_id]
            while q and now - q[0] > 60.0:
                q.popleft()
            if len(q) >= self.per_minute:
                return False
            q.append(now)
            return True

    def has_room(self, session_id: str = "global", now: Optional[float] = None) -> bool:
        """Would one more call be allowed? (No call is counted.)"""
        if self.per_minute <= 0:
            return True
        now = time.monotonic() if now is None else now
        with self._lock:
            q = self._calls[session_id]
            return sum(1 for t in q if now - t <= 60.0) < self.per_minute


class ResumeCache:
    """Experiment answers on disk (SQLite), keyed by session as well as prompt. A round that crashed and is run again gets the same
    answers without paying twice. Two repeats have different sessions, so they stay independent samples."""

    def __init__(self, path: str):
        self.path = path
        self._lock = threading.Lock()
        self._db = sqlite3.connect(path, check_same_thread=False) if path else None
        if self._db:
            self._db.execute("CREATE TABLE IF NOT EXISTS answers (key TEXT PRIMARY KEY, value TEXT NOT NULL)")
            self._db.commit()

    def get(self, key: str):
        if not self._db:
            return None
        with self._lock:
            row = self._db.execute("SELECT value FROM answers WHERE key = ?", (key,)).fetchone()
        return row[0] if row else None

    def put(self, key: str, value: str) -> None:
        if not self._db:
            return
        with self._lock:
            self._db.execute("INSERT OR REPLACE INTO answers (key, value) VALUES (?, ?)", (key, value))
            self._db.commit()


class LRUCache:
    def __init__(self, size: int):
        self.size = size
        self._data: "OrderedDict[str, Any]" = OrderedDict()
        self._lock = threading.Lock()

    @staticmethod
    def key(*parts: Any) -> str:
        return hashlib.sha256(json.dumps(parts, sort_keys=True, default=str).encode("utf-8")).hexdigest()

    def get(self, key: str) -> Any:
        with self._lock:
            if key not in self._data:
                return None
            self._data.move_to_end(key)
            return self._data[key]

    def put(self, key: str, value: Any) -> None:
        if self.size <= 0:
            return
        with self._lock:
            self._data[key] = value
            self._data.move_to_end(key)
            while len(self._data) > self.size:
                self._data.popitem(last=False)


class Metrics:
    """In-memory counters for GET /metrics (reset on restart; the JSONL log is the durable record)."""

    def __init__(self):
        self._lock = threading.Lock()
        self.calls = 0
        self.by_endpoint: Dict[str, int] = defaultdict(int)
        self.validation: Dict[str, int] = defaultdict(int)
        self.fallback_reasons: Dict[str, int] = defaultdict(int)
        self.cache_hits = 0
        self.input_tokens = 0
        self.output_tokens = 0
        self.cost_usd = 0.0
        self.latencies: Deque[float] = deque(maxlen=5000)

    def record(self, endpoint: str, validation: str, fallback_reason: str, cached: bool, latency_ms: float,
               input_tokens: int, output_tokens: int, cost: float) -> None:
        with self._lock:
            self.calls += 1
            self.by_endpoint[endpoint] += 1
            self.validation[validation] += 1
            if fallback_reason:
                self.fallback_reasons[fallback_reason] += 1
            self.cache_hits += int(cached)
            self.input_tokens += input_tokens
            self.output_tokens += output_tokens
            self.cost_usd += cost
            if not cached:
                self.latencies.append(latency_ms)

    @staticmethod
    def _pct(values, q: float) -> float:
        if not values:
            return 0.0
        s = sorted(values)
        i = min(len(s) - 1, max(0, int(round(q * (len(s) - 1)))))
        return round(s[i], 1)

    def snapshot(self, budget: Budget) -> Dict[str, Any]:
        with self._lock:
            lat = list(self.latencies)
            calls = max(1, self.calls)
            return {
                "calls": self.calls, "byEndpoint": dict(self.by_endpoint), "validation": dict(self.validation),
                "fallbackRate": round(self.validation.get("fallback", 0) / calls, 4),
                "fallbackReasons": dict(self.fallback_reasons), "cacheHits": self.cache_hits,
                "inputTokens": self.input_tokens, "outputTokens": self.output_tokens,
                "latencyMsP50": self._pct(lat, 0.5), "latencyMsP95": self._pct(lat, 0.95),
                "costUsd": round(self.cost_usd, 6),
                "spentTodayUsd": {"gameplay": round(budget.spent("gameplay"), 6), "experiment": round(budget.spent("experiment"), 6)},
            }
