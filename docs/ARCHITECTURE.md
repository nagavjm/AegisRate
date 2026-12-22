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

## Phase 2: Sliding Window Counter & Atomic Redis Lua Script

### Algorithm Formula

For a fixed window duration $W$, elapsed time $E$ within the current window, previous window count $C_{\text{prev}}$, and current window count $C_{\text{curr}}$:

$$\text{weight} = \text{clamp}\left(\frac{W - E}{W},\ 0,\ 1\right)$$

$$\text{weightedCount} = C_{\text{curr}} + C_{\text{prev}} \times \text{weight}$$

A request is allowed if $\text{weightedCount} + 1 \le \text{limit}$ (with a `1e-9` floating-point tolerance). Rejected requests do **not** increment the current window counter.

### Algorithm Comparison

| Algorithm | Memory Cost | Boundary Burst Protection | Notes |
|-----------|-------------|---------------------------|-------|
| Fixed Window | Low (1 counter) | Weak (up to 2x burst at boundary) | Simplest but allows spikes across edges |
| Sliding Window Log | High (1 timestamp/req) | Exact | Expensive under high throughput |
| **Sliding Window Counter (AegisRate)** | **Low (2 counters)** | **Strong (weighted overlap)** | **Best balance of accuracy, memory, and speed** |
| Token Bucket | Low | Allows controlled bursts | Great for traffic shaping |
| Leaky Bucket | Low–Medium | Smooth constant outflow | Ideal for strict pacing |

### Atomic Redis Lua Script

Located at `src/AegisRate.Infrastructure/RateLimiting/Scripts/sliding_window_counter.lua` and embedded into `AegisRate.Infrastructure`. Executing `GET` (previous & current), weighted calculation, conditional `INCR`, and `PEXPIRE` inside a single Lua script guarantees atomicity across multiple API instances with no race conditions.

- **Cluster Safety:** Keys use a Redis hash tag `{ruleName:partitionKey}` so both current and previous window keys map to the same hash slot on Redis Cluster / Azure Managed Redis.
- **TTL Hygiene:** Current window keys receive `PEXPIRE = 2 * windowMs + 5s buffer` so previous window data remains available while keys never leak indefinitely.

## Phase 3: Distributed Rate Limiting Middleware & Strategies

- **Six Configurable Strategies (`RateLimitingOptions`, `RateLimitPolicyResolver`):** Global (`10,000/min`), Per IP (`100/min`), Per User (`200/min`), Per API Key (`500/min`, SHA-256 hashed before keying), Per Tenant (`1,000/min`), and Per Endpoint overrides (e.g., `POST /api/login`: `5/min`).
- **Trusted Proxy IP Resolution:** `X-Forwarded-For` is honored only when the immediate remote peer IP is in `RateLimiting:TrustedProxies`.
- **Standard Headers & Responses:** Emits `RateLimit-Limit`, `RateLimit-Remaining`, `RateLimit-Reset`, and `RateLimit-Policy` using the tightest applicable policy. Returns HTTP `429 Too Many Requests` (`ProblemDetails`) with `Retry-After` on rejection.
- **Redis Failure Mode:** Configurable `FailOpen` (allow through, prioritize availability) or `FailClosed` (HTTP `503 Service Unavailable`, prioritize strict protection).

## Phase 4: Distributed Caching Patterns & Origin Provider

- **No Database:** `InMemoryOriginResourceProvider` is a thread-safe `ConcurrentDictionary` seeded with sample records (`res-1`, `res-2`, `res-3`). It is **not persistent** across restarts and **not shared** between multiple API instances.
- **Cache-Aside & Write-Through:** `RedisDistributedCacheService` checks Redis first on reads (populating on miss with TTL) and writes to origin + Redis together on updates.
- **Cache Penetration Defense:** Negative caching stores sentinel `__AEGISRATE_NULL__` with a shorter configurable TTL (`NegativeCacheTtlSeconds`) when origin returns `null`.
- **Cache Stampede Protection:** Acquires a per-key Redis distributed lock (`SET key token NX PX ttlMs`), double-checks the cache, and releases via a token-checked Lua script. Waiters poll briefly with configurable backoff.
- **Cache Avalanche Defense:** Adds randomized jitter (`0..MaxJitterSeconds`) to base TTLs to avoid synchronized expirations.
- **Targeted Invalidation:** `InvalidateResourceAsync` deletes only the exact resource key.
- **Redis Data Structures Demo:** `RedisDataStructuresDemoService` exercises **String**, **Hash**, **List**, **Set**, and **Sorted Set** with TTLs.

## Phase 5: Four Business API Endpoints & Swagger Documentation

Exactly four business endpoints are exposed across three thin controllers:

| Method & Route | Controller | Purpose |
|----------------|------------|---------|
| `GET /api/resources/{id}` | `ResourcesController` | Cache-Aside read with TTL, `X-Cache` header, and negative caching |
| `PUT /api/resources/{id}` | `ResourcesController` | Write-Through update to simulated origin and Redis |
| `DELETE /api/cache/{id}` | `CacheController` | Targeted cache invalidation for a single resource key |
| `POST /api/demo/scenarios/{scenario}` | `DemoScenariosController` | Interactive demos: `cache-aside`, `write-through`, `cache-stampede`, `cache-penetration`, `cache-avalanche` |

Swagger/OpenAPI documents XML comments, request/response DTOs, status codes, `ApiKey` (`X-Api-Key`) and `Bearer` (JWT) security schemes, and `RateLimit-*` / `Retry-After` response headers via `RateLimitHeadersOperationFilter`.

## Phase 6: Redis Failure Handling & Resilience

- **Resilience Policy (`RedisResiliencePolicy`):** Wraps Redis rate limiting and caching calls with:
  - Per-attempt timeout (`OperationTimeoutMs`) using linked `CancellationTokenSource`.
  - Bounded exponential-backoff retries (`MaxRetryAttempts`, `RetryBaseDelayMs`) — never infinite.
  - Thread-safe circuit breaker (`Closed` → `Open` → `HalfOpen`) tripping after `CircuitBreakerFailureThreshold` failures and fast-failing with `RedisCircuitOpenException` for `CircuitBreakerBreakDurationSeconds`.
  - Immediate propagation of caller-initiated `CancellationToken` cancellations without tripping the breaker.
- **Graceful Degradation:** When `EnableCacheGracefulDegradation = true`, cache reads fall back directly to `IOriginResourceProvider`, write-through persists to origin and logs the cache failure, and invalidations return `false`. Rate limiting honors configured `FailOpen` or `FailClosed` (`503`).

## Planned Architecture (Subsequent Phases)

In upcoming phases, the following components will be added incrementally with dedicated Git commits:

- Sliding Window Counter engine and atomic Redis Lua scripts
- Rate limiting middleware supporting Per IP, Per User, Per API Key, Per Tenant, Per Endpoint, and Global limits
- Cache-Aside, Write-Through, Negative Caching, Cache Stampede protection, TTL randomization, and targeted invalidation
- Simulated in-memory origin data provider (documented as non-persistent and not shared across instances)
- Exactly four business endpoints: `GET /api/resources/{id}`, `PUT /api/resources/{id}`, `DELETE /api/cache/{id}`, `POST /api/demo/scenarios/{scenario}`
- Resilience policies (timeouts, retries, circuit breaker, fail-open/fail-closed)
- Azure Managed Redis, Key Vault, Managed Identity, and Application Insights integration
