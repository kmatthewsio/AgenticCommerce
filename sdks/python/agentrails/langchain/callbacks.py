"""
LangSmith callback handler for AgentRails payment tracking.

Automatically tracks x402 payments in LangSmith traces with rich metadata.
"""

import json
import logging
import os
from datetime import datetime
from typing import Any, Dict, List, Optional, Union
from uuid import UUID

from langchain_core.callbacks import BaseCallbackHandler
from langchain_core.tracers.context import tracing_v2_enabled

logger = logging.getLogger(__name__)


def _try_import_langsmith():
    """Try to import langsmith for enhanced tracing."""
    try:
        from langsmith import Client
        return Client
    except ImportError:
        return None


class AgentRailsCallbackHandler(BaseCallbackHandler):
    """
    Callback handler that tracks x402 payments in LangSmith.

    This handler intercepts tool calls and adds payment metadata
    to LangSmith traces, making payments visible alongside agent reasoning.

    Features:
    - Automatic payment tracking in LangSmith traces
    - Custom metadata tags for filtering payments
    - Session-level spending analytics
    - Optional webhooks for payment events

    Example:
        from agentrails.langchain import AgentRailsCallbackHandler, X402FetchTool

        handler = AgentRailsCallbackHandler()
        tool = X402FetchTool(api_key="...")

        agent = create_react_agent(llm, [tool])
        agent.invoke(
            {"input": "Get premium data"},
            config={"callbacks": [handler]}
        )

        # View payments in LangSmith UI with agentrails.* metadata
        print(f"Total spent: ${handler.get_total_spent():.4f} USDC")
    """

    name: str = "AgentRailsCallbackHandler"

    def __init__(
        self,
        log_payments: bool = True,
        payment_callback: Optional[callable] = None,
        track_in_langsmith: bool = True,
        budget_limit_usdc: Optional[float] = None,
    ):
        """
        Initialize the callback handler.

        Args:
            log_payments: Whether to log payments to console (default: True)
            payment_callback: Optional callback function called on each payment
                              Signature: (payment_data: dict) -> None
            track_in_langsmith: Add payment metadata to LangSmith (default: True)
            budget_limit_usdc: Optional spending limit for this session
        """
        super().__init__()
        self.log_payments = log_payments
        self.payment_callback = payment_callback
        self.track_in_langsmith = track_in_langsmith
        self.budget_limit_usdc = budget_limit_usdc
        self.payments: List[Dict[str, Any]] = []
        self.session_start = datetime.utcnow()
        self._langsmith_client = None
        self._run_metadata: Dict[UUID, Dict[str, Any]] = {}

        # Try to initialize LangSmith client
        if self.track_in_langsmith:
            LangSmithClient = _try_import_langsmith()
            if LangSmithClient and os.environ.get("LANGSMITH_API_KEY"):
                try:
                    self._langsmith_client = LangSmithClient()
                    logger.info("[AgentRails] LangSmith tracking enabled")
                except Exception as e:
                    logger.warning(f"[AgentRails] Could not init LangSmith: {e}")

    @property
    def langsmith_enabled(self) -> bool:
        """Check if LangSmith tracking is active."""
        return self._langsmith_client is not None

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
            # Store metadata for this run
            self._run_metadata[run_id] = {
                "tool_name": tool_name,
                "start_time": datetime.utcnow().isoformat(),
                "input_preview": input_str[:200] if input_str else "",
            }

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

            # Check if this was a successful payment
            if result.get("success") and "payment" in result:
                payment = result["payment"]
                amount = payment.get("amount_usdc", 0)

                # Check budget limit
                if self.budget_limit_usdc is not None:
                    total_after = self.get_total_spent() + amount
                    if total_after > self.budget_limit_usdc:
                        logger.warning(
                            f"[AgentRails] Budget limit exceeded: "
                            f"${total_after:.4f} > ${self.budget_limit_usdc:.4f}"
                        )

                payment_record = {
                    "run_id": str(run_id),
                    "parent_run_id": str(parent_run_id) if parent_run_id else None,
                    "payment_id": payment.get("payment_id"),
                    "amount_usdc": amount,
                    "transaction_hash": payment.get("transaction_hash"),
                    "timestamp": datetime.utcnow().isoformat(),
                    "network": payment.get("network"),
                    "recipient": payment.get("recipient"),
                }
                self.payments.append(payment_record)

                if self.log_payments:
                    logger.info(
                        f"[AgentRails] Payment completed: "
                        f"${amount:.4f} USDC "
                        f"(tx: {payment.get('transaction_hash', 'N/A')[:16]}...)"
                    )

                # Call custom callback
                if self.payment_callback:
                    self.payment_callback(payment_record)

                # Update LangSmith run with payment metadata
                if self._langsmith_client and parent_run_id:
                    try:
                        self._update_langsmith_metadata(parent_run_id, payment_record)
                    except Exception as e:
                        logger.debug(f"Could not update LangSmith: {e}")

            # Check for payment in direct result (from x402_payment tool)
            elif result.get("success") and result.get("transaction_hash"):
                payment_record = {
                    "run_id": str(run_id),
                    "parent_run_id": str(parent_run_id) if parent_run_id else None,
                    "amount_usdc": result.get("amount_usdc", 0),
                    "transaction_hash": result.get("transaction_hash"),
                    "recipient": result.get("recipient"),
                    "timestamp": datetime.utcnow().isoformat(),
                }
                self.payments.append(payment_record)

                if self.log_payments:
                    logger.info(
                        f"[AgentRails] Direct payment: "
                        f"${result.get('amount_usdc', 0):.4f} USDC to {result.get('recipient', 'N/A')[:16]}..."
                    )

        except (json.JSONDecodeError, KeyError, TypeError):
            pass
        finally:
            # Clean up run metadata
            self._run_metadata.pop(run_id, None)

    def _update_langsmith_metadata(
        self, run_id: UUID, payment: Dict[str, Any]
    ) -> None:
        """Update LangSmith run with payment metadata."""
        if not self._langsmith_client:
            return

        try:
            # Add custom metadata tags that appear in LangSmith UI
            metadata = {
                "agentrails.payment": True,
                "agentrails.amount_usdc": payment.get("amount_usdc"),
                "agentrails.transaction_hash": payment.get("transaction_hash"),
                "agentrails.payment_id": payment.get("payment_id"),
                "agentrails.network": payment.get("network"),
                "agentrails.session_total_usdc": self.get_total_spent(),
                "agentrails.session_payment_count": self.get_payment_count(),
            }

            # Update the run
            self._langsmith_client.update_run(
                run_id=str(run_id),
                extra={"metadata": metadata},
            )
        except Exception as e:
            logger.debug(f"LangSmith update failed: {e}")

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

        # Clean up
        self._run_metadata.pop(run_id, None)

    def on_chain_end(
        self,
        outputs: Dict[str, Any],
        *,
        run_id: UUID,
        parent_run_id: Optional[UUID] = None,
        **kwargs: Any,
    ) -> None:
        """Called when a chain ends - add session summary."""
        if self.payments and self._langsmith_client and parent_run_id is None:
            # This is the root run - add session summary
            try:
                self._langsmith_client.update_run(
                    run_id=str(run_id),
                    extra={
                        "metadata": {
                            "agentrails.session_summary": True,
                            "agentrails.total_spent_usdc": self.get_total_spent(),
                            "agentrails.total_payments": self.get_payment_count(),
                            "agentrails.session_duration_seconds": (
                                datetime.utcnow() - self.session_start
                            ).total_seconds(),
                        }
                    },
                )
            except Exception as e:
                logger.debug(f"LangSmith session summary failed: {e}")

    def get_total_spent(self) -> float:
        """Get total USDC spent across all payments in this session."""
        return sum(p.get("amount_usdc", 0) or 0 for p in self.payments)

    def get_payment_count(self) -> int:
        """Get number of payments made in this session."""
        return len(self.payments)

    def get_payments(self) -> List[Dict[str, Any]]:
        """Get all payment records from this session."""
        return self.payments.copy()

    def get_session_summary(self) -> Dict[str, Any]:
        """Get a summary of the current session."""
        return {
            "total_spent_usdc": self.get_total_spent(),
            "payment_count": self.get_payment_count(),
            "session_start": self.session_start.isoformat(),
            "session_duration_seconds": (
                datetime.utcnow() - self.session_start
            ).total_seconds(),
            "budget_limit_usdc": self.budget_limit_usdc,
            "budget_remaining_usdc": (
                self.budget_limit_usdc - self.get_total_spent()
                if self.budget_limit_usdc
                else None
            ),
            "langsmith_enabled": self.langsmith_enabled,
            "payments": self.payments,
        }

    def clear_payments(self) -> None:
        """Clear payment history and reset session."""
        self.payments = []
        self.session_start = datetime.utcnow()
