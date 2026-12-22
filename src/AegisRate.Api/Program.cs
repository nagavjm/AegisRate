using System.Reflection;
using AegisRate.Api.Middleware;
using AegisRate.Api.Options;
using AegisRate.Api.Swagger;
using AegisRate.Application;
using AegisRate.Application.Options;
using AegisRate.Infrastructure;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// Structured logging
builder.Logging.ClearProviders();
if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddSimpleConsole(options =>
    {
        options.IncludeScopes = true;
        options.SingleLine = false;
        options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
    });
}
else
{
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.TimestampFormat = "O";
    });
}

// Configuration options
builder.Services.Configure<SwaggerOptions>(
    builder.Configuration.GetSection(SwaggerOptions.SectionName));
builder.Services.Configure<RateLimitingOptions>(
    builder.Configuration.GetSection(RateLimitingOptions.SectionName));

// Clean Architecture layers
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Controller-based API architecture
builder.Services.AddControllers();

// Centralized exception handling (RFC 7807 ProblemDetails)
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// OpenAPI / Swagger UI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "AegisRate API",
        Version = "v1",
        Description = "Distributed Rate Limiting and Distributed Caching API built with ASP.NET Core (.NET 8) and Redis."
    });

    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Description = "API Key authentication via X-Api-Key header for Per-API-Key rate limiting.",
        Name = "X-Api-Key",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Bearer token used for Per-User and Per-Tenant rate limit identification.",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    options.OperationFilter<RateLimitHeadersOperationFilter>();

    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath);
    }
});

var app = builder.Build();

app.UseExceptionHandler();

var swaggerOptions = app.Configuration
    .GetSection(SwaggerOptions.SectionName)
    .Get<SwaggerOptions>() ?? new SwaggerOptions();

if (app.Environment.IsDevelopment() || swaggerOptions.Enabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "AegisRate API v1");
        options.RoutePrefix = "swagger";
    });
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.UseMiddleware<RateLimitingMiddleware>();

app.MapControllers();

// Infrastructure startup log
app.Logger.LogInformation(
    "AegisRate API configured for environment {EnvironmentName} (SwaggerEnabled={SwaggerEnabled}).",
    app.Environment.EnvironmentName,
    app.Environment.IsDevelopment() || swaggerOptions.Enabled);

app.Run();

/// <summary>
/// Exposed for integration testing via WebApplicationFactory.
/// </summary>
public partial class Program
{
}
