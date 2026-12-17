# ADR-0002: Mediator Library Choice

- **Status:** Accepted
- **Date:** 2026-11-30

## Context
Application commands, queries, pipeline behaviors (logging, validation, unit of work), and post-commit domain/integration event notifications require a mediator abstraction. Hemou's licensing policy requires permissive open-source dependencies only (MediatR v13+ moved to a commercial license).

## Decision
Use `Mediator.Abstractions` and `Mediator.SourceGenerator` (`martinothamar`, MIT license, v3.0.2). `Hemou.Application` references `Mediator.Abstractions` only; `Hemou.Api` (and integration test hosts) reference `Mediator.SourceGenerator`.

## Consequences
- Zero runtime reflection dispatch overhead and MIT-licensed.
- `Mediator.SourceGenerator` requires concrete notification types (no open-generic `INotification<T>`), so domain events are wrapped in a non-generic `DomainEventNotification(IDomainEvent)`.
