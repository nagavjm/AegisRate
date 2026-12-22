# AegisRate Architecture Documentation

## Overview

AegisRate follows **Clean Architecture** and **SOLID** principles to keep business rules independent from ASP.NET Core hosting, Redis implementation details, and external infrastructure.

## Layer Responsibilities & Dependency Rule

Dependencies always point inward toward `AegisRate.Domain`:

| Project | Responsibility | Project References |
|---------|----------------|--------------------|
| `AegisRate.Domain` | Core domain models, rate limit policy concepts, domain exceptions | None |
| `AegisRate.Application` | Service/repository interfaces, DTOs, dependency injection entry point | `AegisRate.Domain` |
| `AegisRate.Infrastructure` | Redis connection management (`StackExchange.Redis`), configuration binding, DI registration | `AegisRate.Application`, `AegisRate.Domain` |
| `AegisRate.Api` | ASP.NET Core Web API host, controllers, middleware, exception handling, Swagger/OpenAPI | `AegisRate.Application`, `AegisRate.Infrastructure` |
| `AegisRate.Tests` | Unit, integration, and concurrency tests using xUnit | All source projects |

## Phase 1 Infrastructure Components

1. **Centralized Exception Handling (`GlobalExceptionHandler`)**
   - Uses ASP.NET Core's `IExceptionHandler` + `AddProblemDetails()` to return RFC 7807 `ProblemDetails` JSON responses without leaking internal stack traces in production.
2. **Structured Logging**
   - Configured via `appsettings.json` / `appsettings.Development.json` with `ILogger<T>` and JSON console formatting in non-development environments (or readable structured scopes in development).
3. **Redis Connectivity Infrastructure (`RedisOptions`, `IRedisConnectionProvider`, `RedisConnectionProvider`)**
   - Bound from the `Redis` configuration section with `ValidateDataAnnotations()` and `ValidateOnStart()`.
   - Uses a lazy, thread-safe `IConnectionMultiplexer` provider with `AbortOnConnectFail = false` so the API can start cleanly in local development even before a Redis instance is reachable.
4. **OpenAPI / Swagger UI**
   - Configured with `Swashbuckle.AspNetCore` and XML documentation file inclusion.
   - Controlled via `Swagger:Enabled` configuration so production exposure can be disabled or secured.
5. **No Database Rule**
   - No SQL/NoSQL database packages (EF Core, Dapper, etc.) are included. Redis is the sole external data store.

## Planned Architecture (Subsequent Phases)

In upcoming phases, the following components will be added incrementally with dedicated Git commits:

- Sliding Window Counter engine and atomic Redis Lua scripts
- Rate limiting middleware supporting Per IP, Per User, Per API Key, Per Tenant, Per Endpoint, and Global limits
- Cache-Aside, Write-Through, Negative Caching, Cache Stampede protection, TTL randomization, and targeted invalidation
- Simulated in-memory origin data provider (documented as non-persistent and not shared across instances)
- Exactly four business endpoints: `GET /api/resources/{id}`, `PUT /api/resources/{id}`, `DELETE /api/cache/{id}`, `POST /api/demo/scenarios/{scenario}`
- Resilience policies (timeouts, retries, circuit breaker, fail-open/fail-closed)
- Azure Managed Redis, Key Vault, Managed Identity, and Application Insights integration
