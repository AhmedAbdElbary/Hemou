using Microsoft.AspNetCore.Mvc;

namespace OrderService.Orders;

[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersController : ControllerBase
{
    private readonly OrderValidator _validator;
    private readonly IOrderRepository _repository;

    public OrdersController(OrderValidator validator, IOrderRepository repository)
    {
        _validator = validator;
        _repository = repository;
    }

    /// <summary>
    /// Validates and submits a new order.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> CreateOrder([FromBody] OrderRequest request, CancellationToken ct)
    {
        var result = _validator.Validate(request);
        if (!result.IsValid)
        {
            return BadRequest(new { errors = result.Errors });
        }

        var id = await _repository.SaveAsync(request, ct);
        return CreatedAtAction(nameof(GetOrder), new { id }, new { order_id = id });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetOrder(Guid id, CancellationToken ct)
    {
        var order = await _repository.FindByIdAsync(id, ct);
        return order is null ? NotFound() : Ok(order);
    }
}
