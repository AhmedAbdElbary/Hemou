using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace OrderService.Orders;

/// <summary>Reads stock levels from the Inventory Service before an order is accepted.</summary>
public sealed class InventoryClient
{
    private readonly HttpClient _httpClient;

    public InventoryClient(HttpClient httpClient) => _httpClient = httpClient;

    public async Task<string> GetStockAsync(string sku, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync($"http://inventory-service/api/v1/inventory/{sku}", cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}