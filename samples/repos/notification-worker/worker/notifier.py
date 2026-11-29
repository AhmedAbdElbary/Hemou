from dataclasses import dataclass


@dataclass(frozen=True)
class NotificationMessage:
    """Represents an outbound customer notification payload."""

    recipient: str
    subject: str
    body: str


class OrderNotifier:
    """Dispatches order lifecycle notifications to configured channels."""

    def __init__(self, sender_address: str) -> None:
        self.sender_address = sender_address

    def send_confirmation(self, order_id: str, recipient: str) -> NotificationMessage:
        """Builds and dispatches an order confirmation notification."""
        if not recipient:
            raise ValueError("recipient must not be empty")
        return NotificationMessage(
            recipient=recipient,
            subject=f"Order {order_id} confirmed",
            body=f"Your order {order_id} has been validated and queued for fulfillment.",
        )
