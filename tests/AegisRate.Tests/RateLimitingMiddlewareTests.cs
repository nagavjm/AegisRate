using System.Net;
using System.Security.Claims;
using AegisRate.Api.Middleware;
using AegisRate.Application.Abstractions;
using AegisRate.Application.Options;
using AegisRate.Application.RateLimiting;
using AegisRate.Domain.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace AegisRate.Tests;

public sealed class RateLimitingMiddlewareTests
{
    private static readonly DateTimeOffset FixedReset = DateTimeOffset.FromUnixTimeSeconds(1_700_000_060);

    [Fact]
    public void PolicyResolver_ResolvesAllSixStrategiesAndHashesApiKey()
    {
        var options = new RateLimitingOptions
        {
            EndpointRules =
            [
                new EndpointLimitOptions { Method = "POST", PathPrefix = "/api/login", Name = "login", Limit = 5, WindowSeconds = 60 }
            ]
        };

        var context = new RateLimitClientContext(
            ClientIp: "203.0.113.10",
            UserId: "user-42",
            ApiKey: "secret-api-key-value",
            TenantId: "tenant-acme",
            EndpointKey: "POST:/api/login");

        var checks = RateLimitPolicyResolver.Resolve(options, context, "POST", "/api/login");

        Assert.Equal(6, checks.Count);
        Assert.Contains(checks, c => c.Strategy == RateLimitStrategy.Global && c.Rule.Limit == 10_000);
        Assert.Contains(checks, c => c.Strategy == RateLimitStrategy.PerTenant && c.PartitionKey == "tenant-acme");
        Assert.Contains(checks, c => c.Strategy == RateLimitStrategy.PerUser && c.PartitionKey == "user-42");
        Assert.Contains(checks, c => c.Strategy == RateLimitStrategy.PerIp && c.PartitionKey == "203.0.113.10");
        Assert.Contains(checks, c => c.Strategy == RateLimitStrategy.PerEndpoint && c.Rule.Name == "login" && c.Rule.Limit == 5);

        var apiKeyCheck = Assert.Single(checks, c => c.Strategy == RateLimitStrategy.PerApiKey);
        Assert.DoesNotContain("secret-api-key-value", apiKeyCheck.PartitionKey);
        Assert.Equal(RateLimitPolicyResolver.HashIdentifier("secret-api-key-value"), apiKeyCheck.PartitionKey);
    }

    [Fact]
    public void ResolveClientIp_HonorsForwardedForOnlyForTrustedProxies()
    {
        var trusted = new[] { "10.0.0.5" };

        Assert.Equal("198.51.100.7", RateLimitingMiddleware.ResolveClientIp("10.0.0.5", "198.51.100.7, 10.0.0.5", trusted));
        Assert.Equal("203.0.113.99", RateLimitingMiddleware.ResolveClientIp("203.0.113.99", "198.51.100.7", trusted));
    }

    [Fact]
    public async Task Middleware_AllowsRequestAndWritesRateLimitHeaders()
    {
        var nextCalled = false;
        var middleware = new RateLimitingMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<RateLimitingMiddleware>.Instance);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = "GET";
        httpContext.Request.Path = "/api/resources/123";
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("127.0.0.1");
        httpContext.Response.Body = new MemoryStream();

        var limiter = new StubRateLimiter((key, rule) => new SlidingWindowDecision(
            IsAllowed: true,
            Limit: rule.Limit,
            CurrentWindowCount: 1,
            PreviousWindowCount: 0,
            PreviousWindowWeight: 0.5,
            WeightedCount: 1,
            Remaining: rule.Name == "per-ip" ? 99 : rule.Limit - 1,
            RetryAfter: TimeSpan.Zero,
            ResetAtUtc: FixedReset));

        await middleware.InvokeAsync(httpContext, limiter, Options.Create(new RateLimitingOptions()));

        Assert.True(nextCalled);
        Assert.Equal("100", httpContext.Response.Headers["RateLimit-Limit"]);
        Assert.Equal("99", httpContext.Response.Headers["RateLimit-Remaining"]);
        Assert.Equal(FixedReset.ToUnixTimeSeconds().ToString(), httpContext.Response.Headers["RateLimit-Reset"]);
        Assert.Contains("name=\"per-ip\"", httpContext.Response.Headers["RateLimit-Policy"].ToString());
    }

    [Fact]
    public async Task Middleware_RejectsWith429AndRetryAfterWhenLimitExceeded()
    {
        var nextCalled = false;
        var middleware = new RateLimitingMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<RateLimitingMiddleware>.Instance);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = "GET";
        httpContext.Request.Path = "/api/resources/123";
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("127.0.0.1");
        httpContext.Response.Body = new MemoryStream();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "alice")],
            authenticationType: "Bearer"));

        var limiter = new StubRateLimiter((_, rule) =>
            rule.Name == "per-user"
                ? new SlidingWindowDecision(false, rule.Limit, 200, 0, 0, 200, 0, TimeSpan.FromSeconds(12.3), FixedReset)
                : new SlidingWindowDecision(true, rule.Limit, 1, 0, 0, 1, rule.Limit - 1, TimeSpan.Zero, FixedReset));

        await middleware.InvokeAsync(httpContext, limiter, Options.Create(new RateLimitingOptions()));

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status429TooManyRequests, httpContext.Response.StatusCode);
        Assert.Equal("13", httpContext.Response.Headers.RetryAfter);
        Assert.Equal("0", httpContext.Response.Headers["RateLimit-Remaining"]);
    }

    [Fact]
    public async Task Middleware_ExcludesSwaggerPath()
    {
        var nextCalled = false;
        var middleware = new RateLimitingMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<RateLimitingMiddleware>.Instance);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = "/swagger/v1/swagger.json";

        var limiter = new StubRateLimiter((_, _) => throw new InvalidOperationException("Should not be called."));

        await middleware.InvokeAsync(httpContext, limiter, Options.Create(new RateLimitingOptions()));

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task Middleware_FailOpen_AllowsRequestWhenRedisUnavailable()
    {
        var nextCalled = false;
        var middleware = new RateLimitingMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<RateLimitingMiddleware>.Instance);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = "/api/resources/1";
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;

        var limiter = new StubRateLimiter((_, _) => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"));

        await middleware.InvokeAsync(
            httpContext,
            limiter,
            Options.Create(new RateLimitingOptions { FailureMode = RateLimitFailureMode.FailOpen }));

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task Middleware_FailClosed_Returns503WhenRedisUnavailable()
    {
        var nextCalled = false;
        var middleware = new RateLimitingMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<RateLimitingMiddleware>.Instance);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = "/api/resources/1";
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Response.Body = new MemoryStream();

        var limiter = new StubRateLimiter((_, _) => throw new TimeoutException("redis timeout"));

        await middleware.InvokeAsync(
            httpContext,
            limiter,
            Options.Create(new RateLimitingOptions { FailureMode = RateLimitFailureMode.FailClosed }));

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, httpContext.Response.StatusCode);
    }

    private sealed class StubRateLimiter(Func<string, RateLimitRule, SlidingWindowDecision> handler)
        : ISlidingWindowRateLimiter
    {
        public Task<SlidingWindowDecision> EvaluateAsync(
            string partitionKey,
            RateLimitRule rule,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(handler(partitionKey, rule));
        }
    }
}
