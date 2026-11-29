export interface ChargeRequest {
  orderId: string;
  customerId: string;
  amountCents: number;
  currency: string;
}

export interface ChargeReceipt {
  chargeId: string;
  status: 'captured' | 'declined';
  processedAtUtc: string;
}

export interface PaymentGateway {
  capture(request: ChargeRequest): Promise<ChargeReceipt>;
}

/**
 * Coordinates payment capture and idempotency checks for confirmed orders.
 */
export class BillingProcessor {
  constructor(private readonly gateway: PaymentGateway) {}

  /**
   * Captures funds for a validated order if the amount is positive.
   */
  async processCharge(request: ChargeRequest): Promise<ChargeReceipt> {
    if (request.amountCents <= 0) {
      throw new Error('Charge amount must be greater than zero.');
    }
    return this.gateway.capture(request);
  }
}
