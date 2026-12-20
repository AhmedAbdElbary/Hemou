using System.Threading;
using System.Threading.Tasks;

namespace OrderService.Billing;

/// <summary>Charges accepted orders through the Billing Service gRPC API.</summary>
public sealed class BillingGateway
{
    public const string ChargeMethodPath = "/shop.billing.BillingService/Charge";

    private readonly IGrpcInvoker _invoker;

    public BillingGateway(IGrpcInvoker invoker) => _invoker = invoker;

    public Task<byte[]> ChargeAsync(byte[] chargeRequest, CancellationToken cancellationToken) =>
        _invoker.UnaryAsync(ChargeMethodPath, chargeRequest, cancellationToken);
}