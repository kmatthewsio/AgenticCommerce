"""
X402 Client - HTTP client that automatically handles x402 payment flows.
"""

import base64
import json
import logging
from typing import Any, Optional
from urllib.parse import urljoin

import httpx

from agentrails.models import PaymentRequirements, X402Response

logger = logging.getLogger(__name__)


class X402Client:
    """
    HTTP client that automatically handles x402 (HTTP 402) payment flows.

    When a request returns 402 Payment Required, the client will:
    1. Parse the payment requirements from the response
    2. Request a signed payment from the AgentRails API
    3. Retry the request with the payment signature

    Example:
        client = X402Client(
            api_key="your-agentrails-api-key",
            wallet_address="0x...",
        )

        # This will automatically handle 402 responses
        response = client.get("https://api.example.com/paid-endpoint")
        print(response.data)
    """

    DEFAULT_AGENTRAILS_URL = "https://api.agentrails.io"
    PAYMENT_REQUIRED_HEADER = "payment-required"
    PAYMENT_SIGNATURE_HEADER = "x-payment"
    PAYMENT_RESPONSE_HEADER = "x-payment-response"

    def __init__(
        self,
        api_key: str,
        wallet_address: Optional[str] = None,
        agentrails_url: str = DEFAULT_AGENTRAILS_URL,
        auto_pay: bool = True,
        max_amount_usdc: float = 1.0,
        timeout: float = 30.0,
    ):
        """
        Initialize the X402 client.

        Args:
            api_key: Your AgentRails API key
            wallet_address: Your wallet address for payments (optional, uses default if not set)
            agentrails_url: AgentRails API URL (default: https://api.agentrails.io)
            auto_pay: Automatically pay for 402 responses (default: True)
            max_amount_usdc: Maximum amount to auto-pay in USDC (default: 1.0)
            timeout: Request timeout in seconds (default: 30.0)
        """
        self.api_key = api_key
        self.wallet_address = wallet_address
        self.agentrails_url = agentrails_url.rstrip("/")
        self.auto_pay = auto_pay
        self.max_amount_usdc = max_amount_usdc
        self.timeout = timeout

        self._http = httpx.Client(timeout=timeout)
        self._async_http = None  # Lazy init for async

    def _get_async_client(self) -> httpx.AsyncClient:
        """Get or create async HTTP client."""
        if self._async_http is None:
            self._async_http = httpx.AsyncClient(timeout=self.timeout)
        return self._async_http

    def _parse_402_response(
        self, response: httpx.Response
    ) -> Optional[PaymentRequirements]:
        """Parse payment requirements from a 402 response."""
        # Try header first (base64 encoded)
        header_value = response.headers.get(self.PAYMENT_REQUIRED_HEADER)
        if header_value:
            try:
                decoded = base64.b64decode(header_value).decode("utf-8")
                data = json.loads(decoded)
                accepts = data.get("accepts", [])
                if accepts:
                    return PaymentRequirements.from_dict(accepts[0])
            except Exception as e:
                logger.warning(f"Failed to parse payment header: {e}")

        # Try response body
        try:
            data = response.json()
            accepts = data.get("accepts", [])
            if accepts:
                return PaymentRequirements.from_dict(accepts[0])
        except Exception as e:
            logger.warning(f"Failed to parse payment body: {e}")

        return None

    def _request_payment_signature(
        self,
        requirements: PaymentRequirements,
        resource_url: str,
    ) -> Optional[dict[str, Any]]:
        """Request a payment signature from AgentRails."""
        try:
            # Convert amount from smallest units to USDC
            amount_usdc = int(requirements.max_amount_required) / 1_000_000

            # Check against max amount
            if amount_usdc > self.max_amount_usdc:
                logger.warning(
                    f"Payment amount {amount_usdc} USDC exceeds max {self.max_amount_usdc} USDC"
                )
                return None

            # Request signed payment from AgentRails
            response = self._http.post(
                f"{self.agentrails_url}/api/x402/sign",
                headers={
                    "Authorization": f"Bearer {self.api_key}",
                    "Content-Type": "application/json",
                },
                json={
                    "resource": resource_url,
                    "amount": requirements.max_amount_required,
                    "recipient": requirements.pay_to,
                    "network": requirements.network,
                    "asset": requirements.asset,
                },
            )

            if response.status_code == 200:
                return response.json()
            else:
                logger.error(f"Failed to get payment signature: {response.text}")
                return None

        except Exception as e:
            logger.error(f"Error requesting payment signature: {e}")
            return None

    def fetch(
        self,
        url: str,
        method: str = "GET",
        headers: Optional[dict[str, str]] = None,
        json_data: Optional[dict[str, Any]] = None,
        **kwargs: Any,
    ) -> X402Response:
        """
        Fetch a URL, automatically handling x402 payments.

        Args:
            url: The URL to fetch
            method: HTTP method (default: GET)
            headers: Additional headers
            json_data: JSON body for POST requests
            **kwargs: Additional arguments passed to httpx

        Returns:
            X402Response with the response data or error
        """
        request_headers = headers or {}

        # Make initial request
        response = self._http.request(
            method,
            url,
            headers=request_headers,
            json=json_data,
            **kwargs,
        )

        # If not 402, return response directly
        if response.status_code != 402:
            return X402Response(
                success=response.is_success,
                data=response.json() if response.is_success else None,
                error=response.text if not response.is_success else None,
            )

        # Handle 402 Payment Required
        if not self.auto_pay:
            return X402Response(
                success=False,
                data=None,
                error="Payment required but auto_pay is disabled",
            )

        # Parse payment requirements
        requirements = self._parse_402_response(response)
        if not requirements:
            return X402Response(
                success=False,
                data=None,
                error="Could not parse payment requirements from 402 response",
            )

        logger.info(
            f"Payment required: {int(requirements.max_amount_required) / 1_000_000} USDC "
            f"to {requirements.pay_to}"
        )

        # Get signed payment
        payment = self._request_payment_signature(requirements, url)
        if not payment:
            return X402Response(
                success=False,
                data=None,
                error="Failed to obtain payment signature",
            )

        # Retry with payment signature
        payment_header = base64.b64encode(
            json.dumps(payment.get("paymentPayload", {})).encode()
        ).decode()

        request_headers[self.PAYMENT_SIGNATURE_HEADER] = payment_header

        retry_response = self._http.request(
            method,
            url,
            headers=request_headers,
            json=json_data,
            **kwargs,
        )

        # Parse payment response header
        payment_response = None
        if self.PAYMENT_RESPONSE_HEADER in retry_response.headers:
            try:
                decoded = base64.b64decode(
                    retry_response.headers[self.PAYMENT_RESPONSE_HEADER]
                ).decode()
                payment_response = json.loads(decoded)
            except Exception:
                pass

        if retry_response.is_success:
            return X402Response(
                success=True,
                data=retry_response.json(),
                payment_id=payment_response.get("paymentId") if payment_response else None,
                transaction_hash=payment_response.get("transactionHash") if payment_response else None,
                amount_usdc=int(requirements.max_amount_required) / 1_000_000,
                payer=self.wallet_address,
            )
        else:
            return X402Response(
                success=False,
                data=None,
                error=f"Payment failed: {retry_response.text}",
            )

    def get(self, url: str, **kwargs: Any) -> X402Response:
        """GET request with x402 handling."""
        return self.fetch(url, method="GET", **kwargs)

    def post(
        self, url: str, json_data: Optional[dict[str, Any]] = None, **kwargs: Any
    ) -> X402Response:
        """POST request with x402 handling."""
        return self.fetch(url, method="POST", json_data=json_data, **kwargs)

    # Async methods
    async def afetch(
        self,
        url: str,
        method: str = "GET",
        headers: Optional[dict[str, str]] = None,
        json_data: Optional[dict[str, Any]] = None,
        **kwargs: Any,
    ) -> X402Response:
        """Async version of fetch()."""
        client = self._get_async_client()
        request_headers = headers or {}

        response = await client.request(
            method,
            url,
            headers=request_headers,
            json=json_data,
            **kwargs,
        )

        if response.status_code != 402:
            return X402Response(
                success=response.is_success,
                data=response.json() if response.is_success else None,
                error=response.text if not response.is_success else None,
            )

        if not self.auto_pay:
            return X402Response(
                success=False,
                data=None,
                error="Payment required but auto_pay is disabled",
            )

        requirements = self._parse_402_response(response)
        if not requirements:
            return X402Response(
                success=False,
                data=None,
                error="Could not parse payment requirements",
            )

        payment = self._request_payment_signature(requirements, url)
        if not payment:
            return X402Response(
                success=False,
                data=None,
                error="Failed to obtain payment signature",
            )

        payment_header = base64.b64encode(
            json.dumps(payment.get("paymentPayload", {})).encode()
        ).decode()
        request_headers[self.PAYMENT_SIGNATURE_HEADER] = payment_header

        retry_response = await client.request(
            method,
            url,
            headers=request_headers,
            json=json_data,
            **kwargs,
        )

        if retry_response.is_success:
            return X402Response(
                success=True,
                data=retry_response.json(),
                amount_usdc=int(requirements.max_amount_required) / 1_000_000,
            )
        else:
            return X402Response(
                success=False,
                data=None,
                error=f"Payment failed: {retry_response.text}",
            )

    async def aget(self, url: str, **kwargs: Any) -> X402Response:
        """Async GET request."""
        return await self.afetch(url, method="GET", **kwargs)

    async def apost(
        self, url: str, json_data: Optional[dict[str, Any]] = None, **kwargs: Any
    ) -> X402Response:
        """Async POST request."""
        return await self.afetch(url, method="POST", json_data=json_data, **kwargs)

    def close(self) -> None:
        """Close HTTP clients."""
        self._http.close()
        if self._async_http:
            # Note: async client should be closed with await
            pass

    def __enter__(self) -> "X402Client":
        return self

    def __exit__(self, *args: Any) -> None:
        self.close()
