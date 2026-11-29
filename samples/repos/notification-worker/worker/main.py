from worker.notifier import OrderNotifier


def run_worker(order_id: str, recipient: str) -> str:
    """Entry point for processing a single notification event."""
    notifier = OrderNotifier(sender_address="noreply@example.invalid")
    message = notifier.send_confirmation(order_id=order_id, recipient=recipient)
    return f"Sent '{message.subject}' to {message.recipient}"
