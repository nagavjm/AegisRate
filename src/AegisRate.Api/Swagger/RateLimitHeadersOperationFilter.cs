using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace AegisRate.Api.Swagger;

/// <summary>
/// Documents AegisRate distributed rate limiting response headers across OpenAPI operations.
/// </summary>
public sealed class RateLimitHeadersOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        foreach (var (statusCode, response) in operation.Responses)
        {
            response.Headers ??= new Dictionary<string, OpenApiHeader>();

            response.Headers["RateLimit-Limit"] = new OpenApiHeader
            {
                Description = "Maximum number of requests permitted in the active window.",
                Schema = new OpenApiSchema { Type = "integer" }
            };
            response.Headers["RateLimit-Remaining"] = new OpenApiHeader
            {
                Description = "Estimated remaining requests allowed in the current sliding window.",
                Schema = new OpenApiSchema { Type = "integer" }
            };
            response.Headers["RateLimit-Reset"] = new OpenApiHeader
            {
                Description = "Unix epoch timestamp (seconds) when the current window resets.",
                Schema = new OpenApiSchema { Type = "integer", Format = "int64" }
            };
            response.Headers["RateLimit-Policy"] = new OpenApiHeader
            {
                Description = "Tightest active rate limit policy descriptor.",
                Schema = new OpenApiSchema { Type = "string" }
            };

            if (statusCode == "429")
            {
                response.Headers["Retry-After"] = new OpenApiHeader
                {
                    Description = "Seconds to wait before retrying after receiving HTTP 429.",
                    Schema = new OpenApiSchema { Type = "integer" }
                };
            }
        }
    }
}
