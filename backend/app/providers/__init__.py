from __future__ import annotations

from ..config import Settings
from .base import LLMCall, LLMResult, Provider


def make_provider(settings: Settings) -> Provider:
    """The provider named by LLM_PROVIDER. Real SDKs are imported only when selected."""
    if settings.provider == "anthropic":
        from .anthropic_provider import AnthropicProvider

        return AnthropicProvider(settings)
    if settings.provider == "openai":
        from .openai_provider import OpenAIProvider

        return OpenAIProvider(settings)
    if settings.is_compat:   # ollama | gemini | groq | openrouter | compatible (free options)
        from .compat_provider import CompatProvider

        return CompatProvider(settings)
    from .mock_provider import MockProvider

    return MockProvider()


__all__ = ["LLMCall", "LLMResult", "Provider", "make_provider"]
