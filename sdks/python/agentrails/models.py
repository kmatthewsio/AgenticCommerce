"""
Data models for x402 protocol.
"""

from dataclasses import dataclass, field
from datetime import datetime
from typing import Any, Optional


@dataclass
class PaymentRequirements:
    """x402 payment requirements returned in 402 response."""

    scheme: str
    network: str
    max_amount_required: str
    resource: str
    pay_to: str
    asset: str
    description: Optional[str] = None
    extra: Optional[dict[str, Any]] = None

    @classmethod
    def from_dict(cls, data: dict[str, Any]) -> "PaymentRequirements":
        return cls(
            scheme=data.get("scheme", "exact"),
            network=data.get("network", ""),
            max_amount_required=data.get("maxAmountRequired", "0"),
            resource=data.get("resource", ""),
            pay_to=data.get("payTo", ""),
            asset=data.get("asset", ""),
            description=data.get("description"),
            extra=data.get("extra"),
        )


@dataclass
class Authorization:
    """EIP-3009 authorization data."""

    from_address: str
    to_address: str
    value: str
    valid_after: int
    valid_before: int
    nonce: str

    def to_dict(self) -> dict[str, Any]:
        return {
            "from": self.from_address,
            "to": self.to_address,
            "value": self.value,
            "validAfter": self.valid_after,
            "validBefore": self.valid_before,
            "nonce": self.nonce,
        }


@dataclass
class PaymentPayload:
    """Signed payment payload for x402."""

    x402_version: int
    scheme: str
    network: str
    signature: str
    authorization: Authorization

    def to_dict(self) -> dict[str, Any]:
        return {
            "x402Version": self.x402_version,
            "scheme": self.scheme,
            "network": self.network,
            "payload": {
                "signature": self.signature,
                "authorization": self.authorization.to_dict(),
            },
        }


@dataclass
class X402Response:
    """Response from an x402-protected endpoint after payment."""

    success: bool
    data: Any
    payment_id: Optional[str] = None
    transaction_hash: Optional[str] = None
    amount_usdc: Optional[float] = None
    payer: Optional[str] = None
    error: Optional[str] = None


@dataclass
class PaymentRecord:
    """Record of a completed payment."""

    payment_id: str
    resource: str
    network: str
    amount_usdc: float
    payer_address: str
    recipient_address: str
    transaction_hash: str
    status: str
    created_at: datetime
    settled_at: Optional[datetime] = None

    @classmethod
    def from_dict(cls, data: dict[str, Any]) -> "PaymentRecord":
        return cls(
            payment_id=data.get("paymentId", ""),
            resource=data.get("resource", ""),
            network=data.get("network", ""),
            amount_usdc=float(data.get("amountUsdc", 0)),
            payer_address=data.get("payerAddress", ""),
            recipient_address=data.get("recipientAddress", ""),
            transaction_hash=data.get("transactionHash", ""),
            status=data.get("status", ""),
            created_at=datetime.fromisoformat(
                data.get("createdAt", "").replace("Z", "+00:00")
            ) if data.get("createdAt") else datetime.now(),
            settled_at=datetime.fromisoformat(
                data.get("settledAt", "").replace("Z", "+00:00")
            ) if data.get("settledAt") else None,
        )
