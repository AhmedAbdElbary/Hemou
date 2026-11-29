# Sample Multi-Service Repositories (M8–M10)

These plain source directories provide a reproducible multi-language fixture for Hemou Track B (`SoftwareKnowledge`):

- `order-service` (C#): `OrderValidator.Validate` (`src/Orders/OrderValidator.cs` ~L14–L42), `OrdersController`, `IOrderRepository`, `Dockerfile`, `.gitignore`, and a binary `assets/logo.png` to exercise binary skipping.
- `billing-service` (TypeScript / JavaScript): `BillingProcessor`, `chargeHandler`, `calculateProcessingFee`.
- `notification-worker` (Python / Go): `OrderNotifier`, `run_worker`, `CheckWorkerHealth`.

They are committed as plain directories (no nested `.git` directories).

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
