import { BillingProcessor, ChargeRequest, ChargeReceipt } from '../billing';

/**
 * HTTP handler for POST /api/billing/charges.
 * Validates incoming charge payloads and delegates to BillingProcessor.
 */
export async function chargeHandler(
  processor: BillingProcessor,
  payload: ChargeRequest,
): Promise<{ statusCode: number; body: ChargeReceipt | { error: string } }> {
  if (!payload.orderId || !payload.currency) {
    return {
      statusCode: 400,
      body: { error: 'orderId and currency are required.' },
    };
  }

  const receipt = await processor.processCharge(payload);
  return { statusCode: 200, body: receipt };
}
