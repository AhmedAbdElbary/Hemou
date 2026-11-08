# Contributing to Hemou

Thank you for contributing to Hemou!

## Development Prerequisites
- .NET SDK 10.0+
- Node.js 22+
- Docker Desktop / Docker Engine (for PostgreSQL + pgvector, Ollama, and Testcontainers tests)

## Engineering Rules
1. Follow DDD + Clean Architecture boundaries (`Hemou.Architecture.Tests` enforces them).
2. One class, record, enum, or interface per `.cs` file.
3. Zero hardcoded settings: bind typed options with `ValidateDataAnnotations()` / `IValidateOptions<T>` and `ValidateOnStart()`.
4. Use permissive open-source licenses only (MIT, Apache-2.0, BSD).
5. Use [Conventional Commits](https://www.conventionalcommits.org/) (`feat:`, `fix:`, `refactor:`, `test:`, `ci:`, `docs:`).
6. Never commit secrets, real company documents, or `.env` files.

## Running Checks Locally
```bash
dotnet build Hemou.slnx
dotnet test Hemou.slnx
cd web && npm ci && npm run lint && npm test -- --watch=false && npm run build
```
