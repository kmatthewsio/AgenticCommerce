"""
Example: Basic X402Client usage.

This example shows how to use the X402Client directly
to fetch x402-protected resources.

Requirements:
    pip install agentrails

Usage:
    export AGENTRAILS_API_KEY="your-agentrails-key"
    python basic_client.py
"""

import os
from agentrails import X402Client


def main():
    # Get API key from environment
    api_key = os.environ.get("AGENTRAILS_API_KEY")
    if not api_key:
        print("Please set AGENTRAILS_API_KEY environment variable")
        return

    # Create client with safety limits
    client = X402Client(
        api_key=api_key,
        agentrails_url="https://localhost:7098",  # Local development
        max_amount_usdc=0.10,  # Max $0.10 per request
        auto_pay=True,
    )

    print("="*60)
    print("Example 1: Fetch x402-protected endpoint")
    print("="*60)

    # This endpoint costs $0.001 USDC
    response = client.get(
        "https://localhost:7098/api/x402/utility/hash",
        params={"text": "hello world"},
    )

    if response.success:
        print(f"✅ Success!")
        print(f"   Data: {response.data}")
        if response.amount_usdc:
            print(f"   Paid: ${response.amount_usdc:.4f} USDC")
            print(f"   TX: {response.transaction_hash}")
    else:
        print(f"❌ Error: {response.error}")

    print("\n" + "="*60)
    print("Example 2: Fetch without auto-pay")
    print("="*60)

    # Create client without auto-pay
    manual_client = X402Client(
        api_key=api_key,
        agentrails_url="https://localhost:7098",
        auto_pay=False,  # Don't auto-pay
    )

    response = manual_client.get(
        "https://localhost:7098/api/x402/protected/data"
    )

    if not response.success and "Payment required" in str(response.error):
        print("⚠️  Payment required (auto_pay disabled)")
        print("   Enable auto_pay=True to pay automatically")
    else:
        print(f"Response: {response}")


if __name__ == "__main__":
    main()
