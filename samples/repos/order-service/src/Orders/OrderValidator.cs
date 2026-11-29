namespace OrderService.Orders;

/// <summary>
/// Validates incoming customer orders before persistence and billing dispatch.
/// </summary>
public sealed class OrderValidator
{
    public const int MaxLineItems = 100;
    public const decimal MaxOrderTotal = 500_000m;

    /// <summary>
    /// Validates order identity, currency, line items, and monetary totals.
    /// </summary>
    public ValidationResult Validate(OrderRequest order)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(order.CustomerId))
        {
            errors.Add("CustomerId is required.");
        }

        if (string.IsNullOrWhiteSpace(order.Currency) || order.Currency.Length != 3)
        {
            errors.Add("Currency must be a 3-letter ISO-4217 code.");
        }

        if (order.Items.Count == 0 || order.Items.Count > MaxLineItems)
        {
            errors.Add($"Order must contain between 1 and {MaxLineItems} line items.");
        }

        decimal total = 0m;
        foreach (var item in order.Items)
        {
            if (item.Quantity <= 0 || item.UnitPrice < 0m)
            {
                errors.Add($"Invalid quantity or price for SKU '{item.Sku}'.");
            }
            total += item.Quantity * item.UnitPrice;
        }

        if (total > MaxOrderTotal)
        {
            errors.Add($"Order total {total} exceeds limit {MaxOrderTotal}.");
        }

        return new ValidationResult(errors.Count == 0, errors);
    }
}

public sealed record OrderRequest(string CustomerId, string Currency, IReadOnlyList<OrderLineItem> Items);

public sealed record OrderLineItem(string Sku, int Quantity, decimal UnitPrice);

public sealed record ValidationResult(bool IsValid, IReadOnlyList<string> Errors);
