# AgentRails Python SDK

Python SDK for AgentRails - x402 payments for AI agents.

## Installation

```bash
pip install agentrails

# With LangChain support
pip install agentrails[langchain]

# With all integrations
pip install agentrails[all]
```

## Quick Start

### Basic Usage

```python
from agentrails import X402Client

# Create client
client = X402Client(
    api_key="your-agentrails-api-key",
    max_amount_usdc=0.10,  # Safety limit
)

# Fetch x402-protected resource (payment handled automatically)
response = client.get("https://api.example.com/paid-endpoint")

if response.success:
    print(f"Data: {response.data}")
    print(f"Paid: ${response.amount_usdc} USDC")
    print(f"TX: {response.transaction_hash}")
else:
    print(f"Error: {response.error}")
```

### With LangChain

```python
from langchain_openai import ChatOpenAI
from langchain.agents import create_react_agent, AgentExecutor
from langchain_core.prompts import ChatPromptTemplate
from agentrails.langchain import X402FetchTool, AgentRailsCallbackHandler

# Create x402-enabled tool
fetch_tool = X402FetchTool(
    api_key="your-agentrails-api-key",
    max_amount_usdc=0.10,
)

# Create callback handler for payment tracking
callback = AgentRailsCallbackHandler()

# Create agent
llm = ChatOpenAI(model="gpt-4")
prompt = ChatPromptTemplate.from_messages([
    ("system", "You are a helpful assistant that can fetch paid data."),
    ("human", "{input}"),
    ("placeholder", "{agent_scratchpad}"),
])

agent = create_react_agent(llm, [fetch_tool], prompt)
executor = AgentExecutor(agent=agent, tools=[fetch_tool])

# Run agent
result = executor.invoke(
    {"input": "Get the premium analysis from https://api.example.com/analysis"},
    config={"callbacks": [callback]},
)

print(f"Result: {result}")
print(f"Total spent: ${callback.get_total_spent():.4f} USDC")
```

### Direct Payments

```python
from agentrails.langchain import X402PaymentTool

payment_tool = X402PaymentTool(
    api_key="your-agentrails-api-key",
    max_amount_usdc=1.0,
)

# Send payment
result = payment_tool.invoke({
    "recipient": "0x1234567890abcdef...",
    "amount_usdc": 0.50,
    "memo": "Payment for services",
})
```

## Configuration

### X402Client Options

| Option | Default | Description |
|--------|---------|-------------|
| `api_key` | Required | Your AgentRails API key |
| `wallet_address` | None | Your wallet address (optional) |
| `agentrails_url` | `https://api.agentrails.io` | AgentRails API URL |
| `auto_pay` | `True` | Auto-pay on 402 responses |
| `max_amount_usdc` | `1.0` | Max payment per request |
| `timeout` | `30.0` | Request timeout (seconds) |

### X402FetchTool Options

| Option | Default | Description |
|--------|---------|-------------|
| `api_key` | Required | Your AgentRails API key |
| `max_amount_usdc` | `0.10` | Max payment per request |
| `agentrails_url` | `https://api.agentrails.io` | AgentRails API URL |

## Async Support

```python
import asyncio
from agentrails import X402Client

async def main():
    client = X402Client(api_key="your-key")
    response = await client.aget("https://api.example.com/paid-data")
    print(response.data)

asyncio.run(main())
```

## LangSmith Integration

Track payments directly in LangSmith alongside your LLM traces:

```bash
# Enable LangSmith
export LANGSMITH_API_KEY="lsv2_pt_..."
export LANGCHAIN_TRACING_V2="true"
export LANGCHAIN_PROJECT="my-project"
```

```python
from agentrails.langchain import X402FetchTool, AgentRailsCallbackHandler

# Callback automatically adds metadata to LangSmith
handler = AgentRailsCallbackHandler(
    log_payments=True,
    track_in_langsmith=True,  # Enable LangSmith metadata
    budget_limit_usdc=1.0,    # Optional session budget
)

result = executor.invoke(
    {"input": "Get paid data"},
    config={"callbacks": [handler]}
)

# View in LangSmith UI with metadata:
#   agentrails.payment = true
#   agentrails.amount_usdc = 0.001
#   agentrails.transaction_hash = 0x...
```

## Payment Tracking

The `AgentRailsCallbackHandler` tracks all payments made during an agent session:

```python
from agentrails.langchain import AgentRailsCallbackHandler

handler = AgentRailsCallbackHandler(
    log_payments=True,  # Log to console
    budget_limit_usdc=0.50,  # Session spending limit
    payment_callback=lambda p: print(f"Payment: {p}"),  # Custom callback
)

# After running agent...
summary = handler.get_session_summary()
print(f"Payments made: {summary['payment_count']}")
print(f"Total spent: ${summary['total_spent_usdc']:.4f}")
print(f"Budget remaining: ${summary['budget_remaining_usdc']:.4f}")
```

## Error Handling

```python
response = client.get("https://api.example.com/paid-data")

if not response.success:
    if "Payment required" in response.error:
        print("Payment failed - check wallet balance")
    elif "exceeds max" in response.error:
        print("Payment exceeds safety limit")
    else:
        print(f"Error: {response.error}")
```

## Local Development

Point to local AgentRails instance:

```python
client = X402Client(
    api_key="test-key",
    agentrails_url="https://localhost:7098",
)
```

## Links

- [AgentRails Documentation](https://www.agentrails.io/docs)
- [x402 Protocol Spec](https://www.x402.org)
- [GitHub](https://github.com/agentrails/agentrails-python)

## License

MIT
