"""Settings from environment variables (a local `.env` is loaded if python-dotenv is installed).

API keys are read ONLY by the provider SDKs from their standard variables (ANTHROPIC_API_KEY, OPENAI_API_KEY), or,
for OpenAI-compatible services, from the variable named in the preset (GEMINI_API_KEY, GROQ_API_KEY, ...), which the
provider passes straight to the SDK client. This module only stores the variable NAME; keys are never logged.

Free options (no payment):
  ollama      a model running locally (http://localhost:11434), e.g. qwen2.5:7b - nothing leaves the PC
  gemini      Google Gemini API free tier (key from Google AI Studio), OpenAI-compatible endpoint
  groq        Groq free tier (hosted open models)
  openrouter  OpenRouter ":free" models
"""
from __future__ import annotations

import json
import os
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, Optional, Tuple

try:  # optional: local development convenience
    from dotenv import load_dotenv

    load_dotenv(Path(__file__).resolve().parents[1] / ".env")
except ImportError:  # pragma: no cover
    pass


def _bool(name: str, default: bool) -> bool:
    v = os.getenv(name)
    return default if v is None else v.strip().lower() in ("1", "true", "yes", "on")


def _float(name: str, default: float) -> float:
    v = os.getenv(name)
    return default if v in (None, "") else float(v)


def _int(name: str, default: int) -> int:
    v = os.getenv(name)
    return default if v in (None, "") else int(v)


# USD per million tokens (input, output). Claude prices from the claude-api skill (cached 2026-10-06); Haiku 5.5 uses
# the <= 100K-token prompt rate card, which every LIFTPACT prompt is far below. Override with PRICES_JSON.
# OpenAI-compatible presets: base URL, the env var holding the key (None = no key needed), default timeout (s).
# ollama and gemini URLs verified against their docs (2026-10-30); groq / openrouter are their documented standard
# OpenAI-compatible URLs but were not re-checked in this session.
COMPAT_PRESETS: Dict[str, Tuple[str, Optional[str], float]] = {
    "ollama": ("http://localhost:11434/v1/", None, 60.0),
    "gemini": ("https://generativelanguage.googleapis.com/v1beta/openai/", "GEMINI_API_KEY", 15.0),
    "groq": ("https://api.groq.com/openai/v1", "GROQ_API_KEY", 15.0),
    "openrouter": ("https://openrouter.ai/api/v1", "OPENROUTER_API_KEY", 20.0),
    "compatible": ("", "COMPAT_API_KEY", 20.0),   # any other OpenAI-compatible server: set COMPAT_BASE_URL
}

DEFAULT_PRICES: Dict[str, Tuple[float, float]] = {
    "claude-haiku-5-5": (0.10, 0.50),
    "claude-sonnet-5-5": (2.00, 10.00),
    "claude-opus-5-5": (4.00, 20.00),
    "mock": (0.0, 0.0),
}


@dataclass
class Settings:
    provider: str = field(default_factory=lambda: os.getenv("LLM_PROVIDER", "mock"))  # mock | anthropic | openai
    anthropic_gameplay_model: str = field(default_factory=lambda: os.getenv("ANTHROPIC_GAMEPLAY_MODEL", "claude-haiku-5-5"))
    anthropic_strong_model: str = field(default_factory=lambda: os.getenv("ANTHROPIC_STRONG_MODEL", "claude-sonnet-5-5"))
    anthropic_effort: str = field(default_factory=lambda: os.getenv("ANTHROPIC_EFFORT", "low"))  # latency-sensitive gameplay
    openai_gameplay_model: str = field(default_factory=lambda: os.getenv("OPENAI_GAMEPLAY_MODEL", ""))
    openai_strong_model: str = field(default_factory=lambda: os.getenv("OPENAI_STRONG_MODEL", ""))
    openai_send_temperature: bool = field(default_factory=lambda: _bool("OPENAI_SEND_TEMPERATURE", True))

    # OpenAI-compatible services (LLM_PROVIDER = ollama | gemini | groq | openrouter | compatible)
    compat_base_url: str = field(default_factory=lambda: os.getenv("COMPAT_BASE_URL", ""))
    compat_gameplay_model: str = field(default_factory=lambda: os.getenv("COMPAT_GAMEPLAY_MODEL", ""))
    compat_strong_model: str = field(default_factory=lambda: os.getenv("COMPAT_STRONG_MODEL", ""))
    # json_schema = constrained decoding; json_object = JSON mode + schema in the prompt; prompt = schema in the prompt only.
    # The provider steps down automatically if a server rejects a mode.
    compat_structured: str = field(default_factory=lambda: os.getenv("COMPAT_STRUCTURED", "json_schema"))

    temperature: float = field(default_factory=lambda: _float("LLM_TEMPERATURE", 0.3))
    timeout_s: float = field(default_factory=lambda: _float("LLM_TIMEOUT_S", 8.0))
    max_retries: int = field(default_factory=lambda: _int("LLM_MAX_RETRIES", 1))  # 1 retry on 429/5xx (SDK backoff + jitter)
    max_tokens: int = field(default_factory=lambda: _int("LLM_MAX_TOKENS", 2048))  # room for adaptive thinking + JSON

    log_dir: str = field(default_factory=lambda: os.getenv("LOG_DIR", str(Path(__file__).resolve().parents[1] / "logs" / "backend")))
    log_prompts: bool = field(default_factory=lambda: _bool("LOG_PROMPTS", False))  # experiments only

    rate_limit_per_min: int = field(default_factory=lambda: _int("RATE_LIMIT_PER_MIN", 60))  # per session
    # All sessions together, per minute (0 = off). Keeps a public game inside a free provider's quota; over it, play goes offline.
    global_rate_limit_per_min: int = field(default_factory=lambda: _int("GLOBAL_RATE_LIMIT_PER_MIN", 0))
    budget_gameplay_usd: float = field(default_factory=lambda: _float("DAILY_BUDGET_GAMEPLAY_USD", 2.0))
    budget_experiment_usd: float = field(default_factory=lambda: _float("DAILY_BUDGET_EXPERIMENT_USD", 10.0))
    kill_switch: bool = field(default_factory=lambda: _bool("KILL_SWITCH", False))
    cache_size: int = field(default_factory=lambda: _int("CACHE_SIZE", 2048))
    # Experiments: answers kept on disk per session, so a crashed run resumes without paying twice (empty = off).
    resume_cache_file: str = field(default_factory=lambda: os.getenv("RESUME_CACHE_FILE", ""))
    cors_origins: str = field(default_factory=lambda: os.getenv("CORS_ORIGINS", "*"))

    prices: Dict[str, Tuple[float, float]] = field(default_factory=lambda: {
        **DEFAULT_PRICES, **{k: tuple(v) for k, v in json.loads(os.getenv("PRICES_JSON", "{}")).items()}})

    def __post_init__(self):
        if self.provider in COMPAT_PRESETS:
            url, _, timeout = COMPAT_PRESETS[self.provider]
            self.compat_base_url = self.compat_base_url or url
            if os.getenv("LLM_TIMEOUT_S") in (None, ""):
                self.timeout_s = timeout     # local models need longer, especially for the first (model-loading) call

    @property
    def is_compat(self) -> bool:
        return self.provider in COMPAT_PRESETS

    @property
    def compat_key_env(self) -> Optional[str]:
        return COMPAT_PRESETS[self.provider][1] if self.is_compat else None

    def model_for(self, tier: str) -> str:
        if self.is_compat:
            return self.compat_strong_model if tier == "strong" and self.compat_strong_model else self.compat_gameplay_model
        if self.provider == "anthropic":
            return self.anthropic_strong_model if tier == "strong" else self.anthropic_gameplay_model
        if self.provider == "openai":
            return self.openai_strong_model if tier == "strong" else self.openai_gameplay_model
        return "mock"

    def cost(self, model: str, input_tokens: int, output_tokens: int) -> float:
        if self.provider in ("ollama", "mock"):
            return 0.0                       # runs locally
        price_in, price_out = self.prices.get(model, (0.0, 0.0))  # free tiers: 0 unless PRICES_JSON says otherwise
        return (input_tokens * price_in + output_tokens * price_out) / 1_000_000


settings = Settings()
