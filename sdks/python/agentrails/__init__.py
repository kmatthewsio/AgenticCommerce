"""
AgentRails Python SDK - x402 payments for AI agents.

Basic usage:
    from agentrails import X402Client

    client = X402Client(api_key="your-api-key")
    response = client.fetch("https://api.example.com/paid-endpoint")

With LangChain:
    from agentrails.langchain import X402Tool

    tool = X402Tool(api_key="your-api-key")
    agent = create_react_agent(llm, [tool])
"""

from agentrails.client import X402Client
from agentrails.models import (
    PaymentRequirements,
    PaymentPayload,
    X402Response,
)

__version__ = "0.1.0"
__all__ = [
    "X402Client",
    "PaymentRequirements",
    "PaymentPayload",
    "X402Response",
]
