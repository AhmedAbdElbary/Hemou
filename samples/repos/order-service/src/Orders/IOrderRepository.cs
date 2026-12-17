namespace OrderService.Orders;

/// <summary>
/// Persistence port for customer orders.
/// </summary>
public interface IOrderRepository
{
    Task<OrderRequest?> FindByIdAsync(Guid orderId, CancellationToken cancellationToken = default);
    Task<Guid> SaveAsync(OrderRequest order, CancellationToken cancellationToken = default);
}
