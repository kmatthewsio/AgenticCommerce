"""
Example: LangSmith integration with AgentRails payments.

This example shows how to track x402 payments in LangSmith traces,
giving you full visibility into agent spending alongside LLM calls.

Requirements:
    pip install agentrails[all] langchain-openai langsmith

Environment Variables:
    export LANGSMITH_API_KEY="lsv2_pt_..."
    export LANGCHAIN_TRACING_V2="true"
    export LANGCHAIN_PROJECT="agentrails-payments"  # optional
    export OPENAI_API_KEY="sk-..."
    export AGENTRAILS_API_KEY="your-key"

Usage:
    python langsmith_integration.py
"""

import os
import logging

# Configure logging to see AgentRails messages
logging.basicConfig(level=logging.INFO)

# === Environment Setup ===
# These would normally be set as environment variables
os.environ["LANGCHAIN_TRACING_V2"] = "true"
os.environ["LANGCHAIN_PROJECT"] = "agentrails-payments"
# os.environ["LANGSMITH_API_KEY"] = "lsv2_pt_..."  # Set yours here or as env var
# os.environ["OPENAI_API_KEY"] = "sk-..."
# os.environ["AGENTRAILS_API_KEY"] = "your-key"


def main():
    """Run an agent that makes x402 payments, tracked in LangSmith."""

    # Check required env vars
    required = ["LANGSMITH_API_KEY", "OPENAI_API_KEY"]
    missing = [v for v in required if not os.environ.get(v)]
    if missing:
        print(f"Missing environment variables: {missing}")
        print("Please set them before running this example.")
        return

    # Import after env vars are set
    from langchain_openai import ChatOpenAI
    from langchain.agents import create_tool_calling_agent, AgentExecutor
    from langchain_core.prompts import ChatPromptTemplate
    from langsmith import Client as LangSmithClient

    from agentrails.langchain import X402FetchTool, AgentRailsCallbackHandler

    print("=" * 60)
    print("AgentRails + LangSmith Integration Demo")
    print("=" * 60)

    # Verify LangSmith connection
    try:
        ls_client = LangSmithClient()
        print(f"[OK] LangSmith connected")
        print(f"     Project: {os.environ.get('LANGCHAIN_PROJECT', 'default')}")
    except Exception as e:
        print(f"[ERROR] LangSmith connection failed: {e}")
        return

    # Create x402 tool
    agentrails_key = os.environ.get("AGENTRAILS_API_KEY", "demo-key")
    agentrails_url = os.environ.get("AGENTRAILS_URL", "https://localhost:7098")

    fetch_tool = X402FetchTool(
        api_key=agentrails_key,
        agentrails_url=agentrails_url,
        max_amount_usdc=0.10,  # Safety: max $0.10 per request
    )
    print(f"[OK] X402FetchTool configured (max: $0.10/request)")

    # Create callback handler with budget tracking
    payment_handler = AgentRailsCallbackHandler(
        log_payments=True,
        budget_limit_usdc=0.50,  # Session budget: $0.50
        track_in_langsmith=True,
    )
    print(f"[OK] AgentRailsCallbackHandler configured")
    print(f"     LangSmith tracking: {payment_handler.langsmith_enabled}")
    print(f"     Budget limit: $0.50 USDC")

    # Create LLM
    llm = ChatOpenAI(model="gpt-4o-mini")  # Use mini for lower cost
    print(f"[OK] LLM configured (gpt-4o-mini)")

    # Create prompt
    prompt = ChatPromptTemplate.from_messages([
        ("system", """You are a helpful assistant that can fetch data from paid APIs.

You have access to x402_fetch which can retrieve data from URLs that require payment.
Payment is handled automatically - you just need to provide the URL.

When you successfully fetch paid data, tell the user what you found."""),
        ("human", "{input}"),
        ("placeholder", "{agent_scratchpad}"),
    ])

    # Create agent
    tools = [fetch_tool]
    agent = create_tool_calling_agent(llm, tools, prompt)
    executor = AgentExecutor(
        agent=agent,
        tools=tools,
        verbose=True,
    )
    print(f"[OK] Agent created")
    print()

    # === Run the agent ===
    print("=" * 60)
    print("Running agent (payments will appear in LangSmith)")
    print("=" * 60)
    print()

    try:
        result = executor.invoke(
            {
                "input": (
                    "Can you get the hash of 'hello world' from "
                    f"{agentrails_url}/api/x402/utility/hash?text=hello%20world"
                )
            },
            config={
                "callbacks": [payment_handler],
                "tags": ["agentrails", "demo"],
                "metadata": {"demo": True, "version": "1.0"},
            },
        )

        print()
        print("=" * 60)
        print("Agent Result")
        print("=" * 60)
        print(result.get("output", result))

    except Exception as e:
        print(f"[ERROR] Agent execution failed: {e}")

    # === Print session summary ===
    print()
    print("=" * 60)
    print("Payment Summary")
    print("=" * 60)
    summary = payment_handler.get_session_summary()
    print(f"Total payments: {summary['payment_count']}")
    print(f"Total spent: ${summary['total_spent_usdc']:.4f} USDC")
    print(f"Budget remaining: ${summary['budget_remaining_usdc']:.4f} USDC")
    print(f"Session duration: {summary['session_duration_seconds']:.1f}s")
    print(f"LangSmith enabled: {summary['langsmith_enabled']}")

    if summary['payments']:
        print()
        print("Individual payments:")
        for p in summary['payments']:
            print(f"  - ${p.get('amount_usdc', 0):.4f} USDC")
            print(f"    TX: {p.get('transaction_hash', 'N/A')[:32]}...")

    print()
    print("=" * 60)
    print("View in LangSmith")
    print("=" * 60)
    print(f"https://smith.langchain.com/o/{os.environ.get('LANGCHAIN_PROJECT', 'default')}")
    print()
    print("Look for traces with metadata:")
    print("  - agentrails.payment = true")
    print("  - agentrails.amount_usdc = <amount>")
    print("  - agentrails.transaction_hash = <hash>")


if __name__ == "__main__":
    main()
