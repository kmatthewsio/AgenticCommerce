"""
LangChain integration for AgentRails x402 payments.

Example:
    from langchain.agents import create_react_agent
    from agentrails.langchain import X402Tool, X402FetchTool

    # Tool for fetching x402-protected resources
    fetch_tool = X402FetchTool(api_key="your-api-key")

    # Create agent with x402 capability
    agent = create_react_agent(llm, [fetch_tool])
    agent.invoke({"input": "Get the premium analysis from https://api.example.com/analysis"})
"""

try:
    from agentrails.langchain.tools import X402FetchTool, X402PaymentTool
    from agentrails.langchain.callbacks import AgentRailsCallbackHandler

    __all__ = [
        "X402FetchTool",
        "X402PaymentTool",
        "AgentRailsCallbackHandler",
    ]
except ImportError as e:
    raise ImportError(
        "LangChain integration requires langchain-core. "
        "Install with: pip install agentrails[langchain]"
    ) from e
