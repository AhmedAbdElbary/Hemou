# Sample Multi-Service Repositories (M8–M10)

These plain source directories provide a reproducible multi-language fixture for Hemou Track B (`SoftwareKnowledge`):

- `order-service` (C#): `OrderValidator.Validate` (`src/Orders/OrderValidator.cs` ~L14–L42), `OrdersController` (`POST /api/v1/orders`, `GET /api/v1/orders/{id}`), `IOrderRepository`, `Dockerfile`, `.gitignore`, and a binary `assets/logo.png` to exercise binary skipping.
- `billing-service` (TypeScript / JavaScript): `BillingProcessor`, `chargeHandler`, `calculateProcessingFee`.
- `notification-worker` (Python / Go): `OrderNotifier`, `run_worker`, `CheckWorkerHealth`.

They are committed as plain directories (no nested `.git` directories).

## API contracts (M9)

Contract files are detected by content, so they are indexed wherever they live in a synced repository:

- `order-service/contracts/order-api.yaml` (OpenAPI 3.1): `POST /api/v1/orders` (`CreateOrderRequest` → `201 OrderCreated { order_id }`, validated by `OrderValidator`), `GET /api/v1/orders/{id}`, `POST /api/v1/orders/{id}/cancel`, `GET /health`. Auth fixtures cover `apiKey`, `http` basic/bearer, `oauth2` (scopes), `openIdConnect`, and `mutualTLS`, plus root inheritance (`getOrder`), operation override with OR alternatives and an AND combination (`createOrder`: `oauth2[orders:write]` OR `apiKeyAuth` + `mtls`), and an explicit `security: []` anonymous override (`getHealth`).
- `order-service/contracts/inventory-api.yaml` (OpenAPI 3.0.3): no security declared anywhere, so `GET /api/v1/inventory/{sku}` reports **Unknown (not declared)**, never anonymous.
- `order-service/contracts/order-events.yaml` (AsyncAPI 3.0): `order.created` channel with `send`/`receive` operations and an `order_id` payload.
- `billing-service/proto/billing.proto` (Protobuf): `BillingService.Charge(ChargeRequest) returns (ChargeResponse)` with `order_id`.

## M10 service graph

The service dependency graph is extracted from contracts, client code, and manifests at sync time:

- `order-service/contracts/order-placed-events.yaml` (AsyncAPI 3.0, server `rabbitmq` → `rabbitmq.shop.internal`, `amqp`): Order Service **publishes** `OrderPlaced` (`OrderPlacedPayload { order_id, customer_id, total }`) to `order.placed`.
- `billing-service/contracts/billing-subscriptions.yaml` and `notification-worker/contracts/notification-subscriptions.yaml`: the same channel, message, and payload with `action: receive`, so the canonical nodes `channel:amqp:rabbitmq.shop.internal/order.placed` and `event:amqp:rabbitmq.shop.internal/order.placed#OrderPlaced` merge across the three repositories (two consumers).
- `order-service/docker-compose.yml`: `order-service` depends on `billing-service` (Calls) and `orders-db` (`postgres:16`, ReadsWrites `datastore:postgres/orders-db`).
- `order-service/src/Orders/InventoryClient.cs`: `HttpClient.GetAsync($"http://inventory-service/api/v1/inventory/{sku}")` → Calls `endpoint:http:local/inventory-service:GET /api/v1/inventory/{}`.
- `order-service/src/Billing/BillingGateway.cs`: literal `"/shop.billing.BillingService/Charge"` → Calls `endpoint:grpc:shop.billing.BillingService/Charge` (owned by `billing-service/proto/billing.proto`).
- `billing-service/src/orderLookup.ts`: ``fetch(`http://order-service/api/v1/orders/${orderId}`)`` → Calls `endpoint:http:local/order-service:GET /api/v1/orders/{}`.

## Initialize local Git repositories

Run the helper script from the repository root (idempotent, offline):

```powershell
.\samples\repos\init-sample-repos.ps1 -TargetRoot ".data\sample-repos"
```

Or manually inside a copied directory:

```bash
git init -b main
git config user.name "Hemou Demo"
git config user.email "demo@hemou.local"
git add .
git commit -m "Initial sample commit"
```

## Development configuration (`appsettings.Development.json`)

Point `Hemou:CodeKnowledge:Repositories` at the initialized `file://` repositories:

```json
{
  "Hemou": {
    "CodeKnowledge": {
      "Repositories": [
        {
          "Name": "order-service",
          "RemoteUrl": "file:///D:/Work/repos/hemou/.data/sample-repos/order-service",
          "Branch": "main",
          "AllowedPrincipals": ["role:Engineer", "role:Admin"]
        },
        {
          "Name": "billing-service",
          "RemoteUrl": "file:///D:/Work/repos/hemou/.data/sample-repos/billing-service",
          "Branch": "main",
          "AllowedPrincipals": ["role:Engineer", "role:Admin"]
        },
        {
          "Name": "notification-worker",
          "RemoteUrl": "file:///D:/Work/repos/hemou/.data/sample-repos/notification-worker",
          "Branch": "main",
          "AllowedPrincipals": ["role:Engineer", "role:Admin"]
        }
      ]
    }
  }
}
```
