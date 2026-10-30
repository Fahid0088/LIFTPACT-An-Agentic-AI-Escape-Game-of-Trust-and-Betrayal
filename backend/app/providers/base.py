"""Provider interface: one structured call in, one parsed Pydantic object (or a classified error) out."""
from __future__ import annotations

from dataclasses import dataclass
from typing import Optional, Type

from pydantic import BaseModel


@dataclass
class LLMCall:
    task: str                       # decide | dialogue | extract_promise | extract_claim | probe | judge
    system: str
    user: str
    output_model: Type[BaseModel]
    model: str
    temperature: float              # requested; providers that can't send it log temperature_sent = None
    max_tokens: int
    context: Optional[object] = None  # the request object (the mock uses it to stay schema-valid and legal)


@dataclass
class LLMResult:
    parsed: Optional[BaseModel] = None
    raw_text: str = ""
    error: Optional[str] = None
    # timeout | rate_limit | server | connection | invalid_output | refusal | config | other
    error_kind: Optional[str] = None
    input_tokens: int = 0
    output_tokens: int = 0
    model_id: str = ""
    temperature_sent: Optional[float] = None
    stop_reason: str = ""

    @property
    def ok(self) -> bool:
        return self.parsed is not None and self.error is None


class Provider:
    name = "base"

    async def complete(self, call: LLMCall) -> LLMResult:  # pragma: no cover - interface
        raise NotImplementedError
