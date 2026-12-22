# AegisRate k6 Load Tests

Load testing scripts for verifying AegisRate's distributed Sliding Window Counter rate limiting and Redis caching scenarios under concurrency.

## Prerequisites

- [k6](https://k6.io/docs/get-started/installation/) installed locally
- Local Redis running on `localhost:6379`
- AegisRate API running (`dotnet run --project src/AegisRate.Api`)

## Running Tests

### Rate Limiting Test

```bash
k6 run load-tests/rate-limit-test.js
```

Override the target URL if needed:

```bash
k6 run -e BASE_URL=http://localhost:5034 load-tests/rate-limit-test.js
```

### Caching Scenarios Test

```bash
k6 run load-tests/cache-scenarios-test.js
```
