"""
LangChain tools for x402 payments.
"""

from typing import Any, Optional, Type

from langchain_core.callbacks import CallbackManagerForToolRun
from langchain_core.tools import BaseTool
from pydantic import BaseModel, Field

from agentrails.client import X402Client


class X402FetchInput(BaseModel):
    """Input for X402FetchTool."""

    url: str = Field(description="The URL to fetch (may require x402 payment)")
    method: str = Field(
        default="GET",
        description="HTTP method (GET or POST)",
    )
    body: Optional[str] = Field(
        default=None,
        description="JSON body for POST requests",
    )


class X402FetchTool(BaseTool):
    """
    Tool for fetching x402-protected resources.

    This tool automatically handles HTTP 402 Payment Required responses
    by signing and submitting payments via AgentRails.

    Example:
        from agentrails.langchain import X402FetchTool

        tool = X402FetchTool(
            api_key="your-agentrails-api-key",
            max_amount_usdc=0.10,  # Max $0.10 per request
        )

        # Use in an agent
        result = tool.invoke({"url": "https://api.example.com/paid-data"})
    """

    name: str = "x402_fetch"
    description: str = (
        "Fetch data from a URL that may require payment (x402). "
        "Automatically handles payment if the endpoint returns HTTP 402. "
        "Use this for accessing paid APIs, premium data, or x402-protected resources."
    )
    args_schema: Type[BaseModel] = X402FetchInput

    api_key: str = Field(description="AgentRails API key")
    agentrails_url: str = Field(
        default="https://api.agentrails.io",
        description="AgentRails API URL",
    )
    max_amount_usdc: float = Field(
        default=0.10,
        description="Maximum amount to pay per request in USDC",
    )
    wallet_address: Optional[str] = Field(
        default=None,
        description="Wallet address for payments",
    )

    _client: Optional[X402Client] = None

    def __init__(self, **kwargs: Any):
        super().__init__(**kwargs)
        self._client = X402Client(
            api_key=self.api_key,
            wallet_address=self.wallet_address,
            agentrails_url=self.agentrails_url,
            max_amount_usdc=self.max_amount_usdc,
        )

    def _run(
        self,
        url: str,
        method: str = "GET",
        body: Optional[str] = None,
        run_manager: Optional[CallbackManagerForToolRun] = None,
    ) -> str:
        """Execute the tool."""
        import json as json_module

        json_data = None
        if body:
            try:
                json_data = json_module.loads(body)
            except json_module.JSONDecodeError:
                return f"Error: Invalid JSON body: {body}"

        response = self._client.fetch(
            url=url,
            method=method.upper(),
            json_data=json_data,
        )

        if response.success:
            result = {
                "success": True,
                "data": response.data,
            }
            if response.payment_id:
                result["payment"] = {
                    "payment_id": response.payment_id,
                    "amount_usdc": response.amount_usdc,
                    "transaction_hash": response.transaction_hash,
                }
            return json_module.dumps(result, indent=2)
        else:
            return json_module.dumps({
                "success": False,
                "error": response.error,
            }, indent=2)

    async def _arun(
        self,
        url: str,
        method: str = "GET",
        body: Optional[str] = None,
        run_manager: Optional[CallbackManagerForToolRun] = None,
    ) -> str:
        """Async execution."""
        import json as json_module

        json_data = None
        if body:
            try:
                json_data = json_module.loads(body)
            except json_module.JSONDecodeError:
                return f"Error: Invalid JSON body: {body}"

        response = await self._client.afetch(
            url=url,
            method=method.upper(),
            json_data=json_data,
        )

        if response.success:
            result = {
                "success": True,
                "data": response.data,
            }
            if response.payment_id:
                result["payment"] = {
                    "payment_id": response.payment_id,
                    "amount_usdc": response.amount_usdc,
                    "transaction_hash": response.transaction_hash,
                }
            return json_module.dumps(result, indent=2)
        else:
            return json_module.dumps({
                "success": False,
                "error": response.error,
            }, indent=2)


class X402PaymentInput(BaseModel):
    """Input for direct X402 payment."""

    recipient: str = Field(description="Recipient wallet address (0x...)")
    amount_usdc: float = Field(description="Amount to pay in USDC")
    memo: Optional[str] = Field(default=None, description="Optional payment memo")


class X402PaymentTool(BaseTool):
    """
    Tool for making direct x402 payments.

    Use this when you need to send USDC directly to a wallet address,
    not in response to a 402 requirement.

    Example:
        tool = X402PaymentTool(api_key="your-api-key")
        result = tool.invoke({
            "recipient": "0x1234...",
            "amount_usdc": 0.50,
            "memo": "Payment for services"
        })
    """

    name: str = "x402_payment"
    description: str = (
        "Send a USDC payment to a wallet address. "
        "Use this to pay for services, tip creators, or transfer funds. "
        "Requires recipient address and amount in USDC."
    )
    args_schema: Type[BaseModel] = X402PaymentInput

    api_key: str = Field(description="AgentRails API key")
    agentrails_url: str = Field(
        default="https://api.agentrails.io",
        description="AgentRails API URL",
    )
    max_amount_usdc: float = Field(
        default=1.0,
        description="Maximum amount to pay in USDC",
    )

    def _run(
        self,
        recipient: str,
        amount_usdc: float,
        memo: Optional[str] = None,
        run_manager: Optional[CallbackManagerForToolRun] = None,
    ) -> str:
        """Execute payment."""
        import json
        import httpx

        if amount_usdc > self.max_amount_usdc:
            return json.dumps({
                "success": False,
                "error": f"Amount {amount_usdc} exceeds max {self.max_amount_usdc} USDC",
            })

        try:
            response = httpx.post(
                f"{self.agentrails_url}/api/x402/test/execute-payment",
                headers={
                    "Authorization": f"Bearer {self.api_key}",
                    "Content-Type": "application/json",
                },
                json={
                    "recipientAddress": recipient,
                    "amountUsdc": amount_usdc,
                    "memo": memo,
                },
                timeout=30.0,
            )

            if response.is_success:
                data = response.json()
                return json.dumps({
                    "success": True,
                    "transaction_hash": data.get("transactionHash"),
                    "amount_usdc": amount_usdc,
                    "recipient": recipient,
                }, indent=2)
            else:
                return json.dumps({
                    "success": False,
                    "error": response.text,
                })

        except Exception as e:
            return json.dumps({
                "success": False,
                "error": str(e),
            })

    async def _arun(
        self,
        recipient: str,
        amount_usdc: float,
        memo: Optional[str] = None,
        run_manager: Optional[CallbackManagerForToolRun] = None,
    ) -> str:
        """Async payment execution."""
        import json
        import httpx

        if amount_usdc > self.max_amount_usdc:
            return json.dumps({
                "success": False,
                "error": f"Amount {amount_usdc} exceeds max {self.max_amount_usdc} USDC",
            })

        try:
            async with httpx.AsyncClient() as client:
                response = await client.post(
                    f"{self.agentrails_url}/api/x402/test/execute-payment",
                    headers={
                        "Authorization": f"Bearer {self.api_key}",
                        "Content-Type": "application/json",
                    },
                    json={
                        "recipientAddress": recipient,
                        "amountUsdc": amount_usdc,
                        "memo": memo,
                    },
                    timeout=30.0,
                )

                if response.is_success:
                    data = response.json()
                    return json.dumps({
                        "success": True,
                        "transaction_hash": data.get("transactionHash"),
                        "amount_usdc": amount_usdc,
                        "recipient": recipient,
                    }, indent=2)
                else:
                    return json.dumps({
                        "success": False,
                        "error": response.text,
                    })

        except Exception as e:
            return json.dumps({
                "success": False,
                "error": str(e),
            })
