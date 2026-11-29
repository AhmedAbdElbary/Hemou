/**
 * Calculates flat processing fee in minor currency units.
 * @param {number} amountCents
 * @returns {number}
 */
export function calculateProcessingFee(amountCents) {
  if (amountCents <= 0) {
    return 0;
  }
  return Math.round(amountCents * 0.029) + 30;
}
