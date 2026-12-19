export interface OrderSummary {
  order_id: string;
  customer_id: string;
  total: number;
}

// Loads the order being charged from the Order Service.
export async function lookupOrder(orderId: string): Promise<OrderSummary> {
  const response = await fetch(`http://order-service/api/v1/orders/${orderId}`);
  if (!response.ok) {
    throw new Error(`Order lookup failed with status ${response.status}`);
  }

  return (await response.json()) as OrderSummary;
}