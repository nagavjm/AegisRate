using System.ComponentModel.DataAnnotations;

namespace AegisRate.Infrastructure.Options;

/// <summary>
/// Configuration options for Redis connectivity.
/// </summary>
public sealed class RedisOptions
{
    /// <summary>
    /// Configuration section name in appsettings.
    /// </summary>
    public const string SectionName = "Redis";

    /// <summary>
    /// Redis connection string or host:port endpoint. Never commit production credentials to source control.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string ConnectionString { get; set; } = "localhost:6379";

    /// <summary>
    /// Key prefix used to namespace all AegisRate keys in Redis.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string KeyPrefix { get; set; } = "aegisrate:";

    /// <summary>
    /// Enables TLS for Redis connections (recommended/required for Azure Managed Redis).
    /// </summary>
    public bool UseSsl { get; set; }

    /// <summary>
    /// Connection timeout in milliseconds.
    /// </summary>
    [Range(100, 60000)]
    public int ConnectTimeoutMs { get; set; } = 5000;

    /// <summary>
    /// Synchronous operation timeout in milliseconds.
    /// </summary>
    [Range(100, 60000)]
    public int SyncTimeoutMs { get; set; } = 5000;

    /// <summary>
    /// Number of connection retry attempts performed by the client.
    /// </summary>
    [Range(0, 10)]
    public int ConnectRetry { get; set; } = 3;

    /// <summary>
    /// When false, the API can start up even if Redis is temporarily unavailable.
    /// </summary>
    public bool AbortOnConnectFail { get; set; }
}
