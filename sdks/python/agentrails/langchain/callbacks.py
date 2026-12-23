"""
LangSmith callback handler for AgentRails payment tracking.
"""

import json
import logging
from typing import Any, Dict, List, Optional, Union
from uuid import UUID

from langchain_core.callbacks import BaseCallbackHandler
from langchain_core.outputs import LLMResult

logger = logging.getLogger(__name__)


class AgentRailsCallbackHandler(BaseCallbackHandler):
    """
    Callback handler that tracks x402 payments in LangSmith.

    This handler intercepts tool calls and adds payment metadata
    to LangSmith traces, making payments visible alongside agent reasoning.

    Example:
        from agentrails.langchain import AgentRailsCallbackHandler, X402FetchTool

        handler = AgentRailsCallbackHandler()
        tool = X402FetchTool(api_key="...")

        agent = create_react_agent(llm, [tool])
        agent.invoke(
            {"input": "Get premium data"},
            config={"callbacks": [handler]}
        )

        # Payments will appear in LangSmith traces with metadata
    """

    def __init__(
        self,
        log_payments: bool = True,
        payment_callback: Optional[callable] = None,
    ):
        """
        Initialize the callback handler.

        Args:
            log_payments: Whether to log payments to console (default: True)
            payment_callback: Optional callback function called on each payment
                              Signature: (payment_data: dict) -> None
        """
        super().__init__()
        self.log_payments = log_payments
        self.payment_callback = payment_callback
        self.payments: List[Dict[str, Any]] = []

    def on_tool_start(
        self,
        serialized: Dict[str, Any],
        input_str: str,
        *,
        run_id: UUID,
        parent_run_id: Optional[UUID] = None,
        tags: Optional[List[str]] = None,
        metadata: Optional[Dict[str, Any]] = None,
        inputs: Optional[Dict[str, Any]] = None,
        **kwargs: Any,
    ) -> None:
        """Called when a tool starts running."""
        tool_name = serialized.get("name", "")
        if tool_name in ("x402_fetch", "x402_payment"):
            if self.log_payments:
                logger.info(f"[AgentRails] Starting {tool_name}: {input_str[:100]}...")

    def on_tool_end(
        self,
        output: str,
        *,
        run_id: UUID,
        parent_run_id: Optional[UUID] = None,
        tags: Optional[List[str]] = None,
        **kwargs: Any,
    ) -> None:
        """Called when a tool finishes running."""
        try:
            result = json.loads(output)
            if result.get("success") and "payment" in result:
                payment = result["payment"]
                payment_record = {
                    "run_id": str(run_id),
                    "payment_id": payment.get("payment_id"),
                    "amount_usdc": payment.get("amount_usdc"),
                    "transaction_hash": payment.get("transaction_hash"),
                }
                self.payments.append(payment_record)

                if self.log_payments:
                    logger.info(
                        f"[AgentRails] Payment completed: "
                        f"${payment.get('amount_usdc', 0):.4f} USDC "
                        f"(tx: {payment.get('transaction_hash', 'N/A')[:16]}...)"
                    )

                if self.payment_callback:
                    self.payment_callback(payment_record)

        except (json.JSONDecodeError, KeyError):
            pass

    def on_tool_error(
        self,
        error: Union[Exception, KeyboardInterrupt],
        *,
        run_id: UUID,
        parent_run_id: Optional[UUID] = None,
        tags: Optional[List[str]] = None,
        **kwargs: Any,
    ) -> None:
        """Called when a tool errors."""
        if self.log_payments:
            logger.error(f"[AgentRails] Tool error: {error}")

    def get_total_spent(self) -> float:
        """Get total USDC spent across all payments in this session."""
        return sum(p.get("amount_usdc", 0) for p in self.payments)

    def get_payment_count(self) -> int:
        """Get number of payments made in this session."""
        return len(self.payments)

    def get_payments(self) -> List[Dict[str, Any]]:
        """Get all payment records from this session."""
        return self.payments.copy()

    def clear_payments(self) -> None:
        """Clear payment history."""
        self.payments = []
