# AegisRate

An industry-standard **Distributed Rate Limiting** and **Distributed Caching** learning application built with **ASP.NET Core Web API (.NET 8)** and **Azure Managed Redis** (with Local Redis for development).

> **Note:** No relational or NoSQL database is used. Redis is the only external data storage service. A simulated in-memory origin data provider will be used for resource demonstrations in a later phase (not persistent and not shared across multiple API instances).

---

## Project Status

**Current Phase:** Phase 8 — Azure Deployment, Kubernetes, Monitoring & Final Docs (uncommitted in working tree)

- Phase 1: Clean Architecture solution (`AegisRate.sln`), Swagger UI, structured logging, centralized exception handling, Redis connectivity infrastructure
- Phase 2: Sliding Window Counter domain model & calculator, embedded atomic Redis Lua script, `RedisSlidingWindowRateLimiter` with cluster hash-tag keys, and unit tests
- Phase 3: Configurable strategies (Global, Per IP, Per User, Per API Key, Per Tenant, Per Endpoint), trusted proxy IP resolution, hashed API keys, `RateLimit-*` / `Retry-After` headers, HTTP `429 ProblemDetails`, and Fail-Open / Fail-Closed handling
- Phase 4: Simulated in-memory origin provider (non-persistent, not shared across instances), Cache-Aside, Write-Through, Negative Caching, TTL jitter, Cache Stampede protection (distributed lock + Lua release), targeted invalidation, and Redis String/Hash/List/Set/Sorted Set demo service
- Phase 5: Exactly four business API endpoints (`GET /api/resources/{id}`, `PUT /api/resources/{id}`, `DELETE /api/cache/{id}`, `POST /api/demo/scenarios/{scenario}`) and enhanced Swagger/OpenAPI docs (JWT Bearer, API Key, and `RateLimit-*`/`Retry-After` headers)
- Phase 6: `RedisResiliencePolicy` (per-attempt timeout, bounded exponential backoff retries, `Closed`/`Open`/`HalfOpen` circuit breaker, `RedisCircuitOpenException`, caller `CancellationToken` propagation) and graceful cache degradation to origin
- Phase 7: Concurrency & multi-instance simulation tests, opt-in real Redis integration tests (`AEGISRATE_RUN_REDIS_TESTS=true`), and k6 load testing scripts (`load-tests/`)
- Phase 8: `IAegisRateMetrics` / `AegisRateMetrics` (`System.Diagnostics.Metrics`), `appsettings.Production.json`, Azure Bicep template (`infra/main.bicep`), `Dockerfile`, Kubernetes manifests (`k8s/`), and [Azure Deployment Guide](docs/AZURE_DEPLOYMENT.md)

---

## Solution Structure

```text
AegisRate/
├── AegisRate.sln
├── README.md
├── .gitignore
├── docs/
│   └── ARCHITECTURE.md
├── src/
│   ├── AegisRate.Domain/          # Core domain layer (no external project dependencies)
│   ├── AegisRate.Application/     # Application layer (references Domain)
│   ├── AegisRate.Infrastructure/  # Redis connectivity & external services (references Application, Domain)
│   └── AegisRate.Api/             # ASP.NET Core Web API host (references Application, Infrastructure)
└── tests/
    └── AegisRate.Tests/           # xUnit unit, integration, and concurrency tests
```

---

## Architecture Overview

```mermaid
flowchart TD
    Api["AegisRate.Api\n(Controllers, Middleware, Swagger, DI Host)"]
    App["AegisRate.Application\n(Abstractions, Interfaces, Use Cases)"]
    Infra["AegisRate.Infrastructure\n(Redis Connection, Logging, Providers)"]
    Domain["AegisRate.Domain\n(Entities, Value Objects, Rules)"]
    Tests["AegisRate.Tests\n(xUnit Tests)"]

    Api --> App
    Api --> Infra
    Infra --> App
    Infra --> Domain
    App --> Domain
    Tests --> Api
    Tests --> App
    Tests --> Infra
    Tests --> Domain
```

---

## Planned Features (Subsequent Phases)

1. **Distributed Rate Limiting (Sliding Window Counter)**
   - Atomic Redis Lua scripts for previous/current window counter weighting
   - Strategies: Per IP, Per User, Per API Key, Per Tenant, Per Endpoint, Global
   - HTTP `429 Too Many Requests`, `Retry-After`, and `RateLimit-*` response headers
2. **Distributed Caching Patterns**
   - Cache-Aside, Write-Through, TTL & TTL randomization, Targeted invalidation
   - Negative caching, Cache stampede protection, Cache penetration & avalanche demos
   - Redis String, Hash, List, Set, and Sorted Set demonstrations
3. **Exactly Four Business API Endpoints**
   - `GET /api/resources/{id}`
   - `PUT /api/resources/{id}`
   - `DELETE /api/cache/{id}`
   - `POST /api/demo/scenarios/{scenario}`
4. **Resilience, Security & Monitoring**
   - Timeout, retry, circuit breaker, fail-open/fail-closed policies
   - JWT, API Key, Tenant identification, Trusted Proxy config, TLS, Key Vault, Managed Identity
   - Azure Application Insights & structured telemetry
5. **Testing & Load Testing**
   - xUnit unit, integration, and concurrency tests + k6 load tests

---

## Local Development

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (or newer SDK targeting `net8.0`)
- Local Redis server (default `localhost:6379`) — optional for booting the initial infrastructure

### Build & Run

```bash
dotnet restore
dotnet build
dotnet run --project src/AegisRate.Api
```

Once running in `Development`, open Swagger UI at:

- `http://localhost:5180/swagger` (or the URL printed in the console output)

### Configuration

Redis settings are configured under the `Redis` section in `src/AegisRate.Api/appsettings.json` and `src/AegisRate.Api/appsettings.Development.json`.

> **Security:** Never commit secrets, passwords, or Azure Redis access keys to source control. Use User Secrets (`dotnet user-secrets`) locally and Azure Key Vault / Managed Identity in production.

---

## Documentation

- [Architecture & Initial Setup Notes](docs/ARCHITECTURE.md)

---

## Git Commit History & Progress

| Phase | Description | Status |
|-------|-------------|--------|
| 1 | Initial infrastructure & Clean Architecture setup | Completed (pushed: `ba0521f`) |
| 2 | Sliding Window Counter & Redis Lua scripts | Completed (uncommitted) |
| 3 | Distributed rate limiting middleware & strategies | Completed |
| 4 | Distributed caching patterns & origin provider | Completed |
| 5 | Four business API endpoints & Swagger docs | Completed |
| 6 | Redis failure handling & resilience | Completed |
| 7 | Tests (xUnit + concurrency + k6) | Completed |
| 8 | Azure deployment, Kubernetes, App Insights & docs | Completed (uncommitted) |
