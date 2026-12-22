namespace AegisRate.Api.Options;

/// <summary>
/// Controls OpenAPI and Swagger UI exposure per environment.
/// </summary>
public sealed class SwaggerOptions
{
    /// <summary>
    /// Configuration section name in appsettings.
    /// </summary>
    public const string SectionName = "Swagger";

    /// <summary>
    /// Indicates whether Swagger JSON and UI endpoints are enabled.
    /// </summary>
    public bool Enabled { get; set; }
}
