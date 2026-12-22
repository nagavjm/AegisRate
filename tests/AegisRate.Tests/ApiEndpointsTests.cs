using System.Reflection;
using AegisRate.Api.Controllers;
using AegisRate.Application.Abstractions;
using AegisRate.Application.DTOs;
using AegisRate.Domain.Caching;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace AegisRate.Tests;

public sealed class ApiEndpointsTests
{
    [Fact]
    public void ApiAssembly_ExposesExactlyFourBusinessEndpoints()
    {
        var apiAssembly = typeof(ResourcesController).Assembly;
        var controllerActions = apiAssembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Select(m => (Controller: t.Name, Method: m.Name)))
            .ToList();

        Assert.Equal(4, controllerActions.Count);
        Assert.Contains(controllerActions, a => a.Controller == nameof(ResourcesController) && a.Method == nameof(ResourcesController.GetByIdAsync));
        Assert.Contains(controllerActions, a => a.Controller == nameof(ResourcesController) && a.Method == nameof(ResourcesController.UpdateAsync));
        Assert.Contains(controllerActions, a => a.Controller == nameof(CacheController) && a.Method == nameof(CacheController.InvalidateAsync));
        Assert.Contains(controllerActions, a => a.Controller == nameof(DemoScenariosController) && a.Method == nameof(DemoScenariosController.RunScenarioAsync));
    }

    [Fact]
    public async Task ResourcesController_GetReturnsOkAndNotFoundWithCacheHeader()
    {
        var fakeCache = new FakeDistributedCacheService();
        var controller = new ResourcesController(fakeCache)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var okResult = await controller.GetByIdAsync("res-1", CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(okResult.Result);
        var payload = Assert.IsType<ResourceResponse>(ok.Value);
        Assert.Equal("res-1", payload.Resource.Id);
        Assert.Equal("Miss", controller.Response.Headers["X-Cache"]);

        var notFoundResult = await controller.GetByIdAsync("missing-99", CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(notFoundResult.Result);
        Assert.Equal("NotFound", controller.Response.Headers["X-Cache"]);
    }

    [Fact]
    public async Task ResourcesController_PutCallsWriteThrough()
    {
        var fakeCache = new FakeDistributedCacheService();
        var controller = new ResourcesController(fakeCache)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.UpdateAsync(
            "res-1",
            new UpdateResourceRequest { Name = "Updated", Description = "Desc", Category = "config" },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var item = Assert.IsType<ResourceItem>(ok.Value);
        Assert.Equal("Updated", item.Name);
        Assert.Equal("WriteThrough", controller.Response.Headers["X-Cache"]);
    }

    [Fact]
    public async Task CacheController_DeleteInvalidatesTargetKey()
    {
        var fakeCache = new FakeDistributedCacheService();
        var controller = new CacheController(fakeCache);

        var result = await controller.InvalidateAsync("res-1", CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var payload = Assert.IsType<CacheInvalidationResponse>(ok.Value);
        Assert.Equal("res-1", payload.ResourceId);
        Assert.True(payload.Invalidated);
    }

    [Theory]
    [InlineData("cache-aside")]
    [InlineData("write-through")]
    [InlineData("cache-stampede")]
    [InlineData("cache-penetration")]
    [InlineData("cache-avalanche")]
    public async Task DemoScenariosController_SupportsAllFiveScenarios(string scenario)
    {
        var fakeCache = new FakeDistributedCacheService();
        var controller = new DemoScenariosController(fakeCache)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.RunScenarioAsync(
            scenario,
            new DemoScenarioRequest { ResourceId = "res-1", RequestCount = 3 },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var payload = Assert.IsType<DemoScenarioResponse>(ok.Value);
        Assert.Equal(scenario, payload.Scenario);
        Assert.NotEmpty(payload.Summary);
    }

    [Fact]
    public async Task DemoScenariosController_ReturnsBadRequestForUnknownScenario()
    {
        var controller = new DemoScenariosController(new FakeDistributedCacheService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.RunScenarioAsync("unknown", new DemoScenarioRequest(), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    private sealed class FakeDistributedCacheService : IDistributedCacheService
    {
        public Task<CacheReadResult<ResourceItem>> GetResourceCacheAsideAsync(
            string id,
            bool enableNegativeCaching = true,
            bool enableStampedeProtection = false,
            CancellationToken cancellationToken = default)
        {
            if (id.StartsWith("missing-", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new CacheReadResult<ResourceItem>(
                    null,
                    CacheLookupOutcome.NotFound,
                    $"aegisrate:test:cache:resource:{id}",
                    TimeSpan.FromSeconds(15),
                    1.2));
            }

            var item = new ResourceItem(id, "Sample", "Desc", "demo", 1, DateTimeOffset.UtcNow);
            return Task.FromResult(new CacheReadResult<ResourceItem>(
                item,
                CacheLookupOutcome.Miss,
                $"aegisrate:test:cache:resource:{id}",
                TimeSpan.FromSeconds(62),
                2.5));
        }

        public Task<ResourceItem> WriteThroughResourceAsync(
            string id,
            string name,
            string description,
            string category,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ResourceItem(id, name, description, category, 2, DateTimeOffset.UtcNow));
        }

        public Task<bool> InvalidateResourceAsync(string id, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }
}
