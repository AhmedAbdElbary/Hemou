# ADR-0001: DDD and Clean Architecture Modular Monolith

- **Status:** Accepted
- **Date:** 2026-11-30

## Context
Hemou started in M0 with a single `Hemou.Core` project. As M1 introduces durable ingestion, blob storage, parsing, chunking, and retrieval projections—with future milestones adding document intelligence, workflows, audit, and Track B code knowledge—we need strict dependency boundaries without microservice operational overhead.

## Decision
Split `Hemou.Core` into layer projects (`Hemou.SharedKernel`, `Hemou.Domain`, `Hemou.Application`, `Hemou.Infrastructure`, `Hemou.Api`) organized by bounded-context namespaces (`Knowledge`, `Retrieval`, `Conversation`, etc.). Enforce inward-only dependencies, Domain/SharedKernel purity (zero framework/vendor SDKs), and bounded-context isolation (cross-context calls allowed only via `Hemou.Application.<Target>.Contracts`) using automated `NetArchTest.Rules` architecture tests.

## Consequences
- Compile-time and test-time enforcement of clean boundaries.
- Single deployable host (`Hemou.Api`) with clear seams for future extraction if ever needed.
