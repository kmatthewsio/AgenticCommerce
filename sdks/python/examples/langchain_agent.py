"""
Example: LangChain agent with x402 payment capability.

This example shows how to create a LangChain agent that can
automatically pay for x402-protected API endpoints.

Requirements:
    pip install agentrails[langchain] langchain-openai

Usage:
    export OPENAI_API_KEY="your-openai-key"
    export AGENTRAILS_API_KEY="your-agentrails-key"
    python langchain_agent.py
"""

import os

from langchain_openai import ChatOpenAI
from langchain.agents import create_tool_calling_agent, AgentExecutor
from langchain_core.prompts import ChatPromptTemplate

from agentrails.langchain import X402FetchTool, X402PaymentTool, AgentRailsCallbackHandler


def main():
    # Get API keys from environment
    openai_key = os.environ.get("OPENAI_API_KEY")
    agentrails_key = os.environ.get("AGENTRAILS_API_KEY")

    if not openai_key or not agentrails_key:
        print("Please set OPENAI_API_KEY and AGENTRAILS_API_KEY environment variables")
        return

    # Create x402 tools
    fetch_tool = X402FetchTool(
        api_key=agentrails_key,
        max_amount_usdc=0.10,  # Safety: max $0.10 per request
    )

    payment_tool = X402PaymentTool(
        api_key=agentrails_key,
        max_amount_usdc=1.0,  # Safety: max $1.00 per payment
    )

    # Create callback handler for payment tracking
    payment_handler = AgentRailsCallbackHandler(
        log_payments=True,
        payment_callback=lambda p: print(f"\n💰 Payment recorded: {p}\n"),
    )

    # Create LLM
    llm = ChatOpenAI(
        model="gpt-4",
        api_key=openai_key,
    )

    # Create prompt
    prompt = ChatPromptTemplate.from_messages([
        ("system", """You are a helpful assistant with the ability to access paid APIs.

You have two tools available:
1. x402_fetch - Fetch data from URLs that may require payment
2. x402_payment - Send USDC payments to wallet addresses

When fetching paid data, the payment is handled automatically.
Always confirm with the user before making direct payments."""),
        ("human", "{input}"),
        ("placeholder", "{agent_scratchpad}"),
    ])

    # Create agent
    tools = [fetch_tool, payment_tool]
    agent = create_tool_calling_agent(llm, tools, prompt)
    executor = AgentExecutor(
        agent=agent,
        tools=tools,
        verbose=True,
    )

    # Example 1: Fetch paid data
    print("\n" + "="*60)
    print("Example 1: Fetching x402-protected data")
    print("="*60 + "\n")

    result = executor.invoke(
        {"input": "What is the current sentiment analysis available at https://api.agentrails.io/api/x402/utility/sentiment?text=AI%20agents%20are%20the%20future"},
        config={"callbacks": [payment_handler]},
    )
    print(f"\nResult: {result['output']}")

    # Print payment summary
    print("\n" + "="*60)
    print("Payment Summary")
    print("="*60)
    print(f"Total payments: {payment_handler.get_payment_count()}")
    print(f"Total spent: ${payment_handler.get_total_spent():.4f} USDC")
    for payment in payment_handler.get_payments():
        print(f"  - {payment['payment_id']}: ${payment['amount_usdc']:.4f}")


if __name__ == "__main__":
    main()
