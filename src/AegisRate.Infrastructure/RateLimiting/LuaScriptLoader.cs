using System.Collections.Concurrent;
using System.Reflection;

namespace AegisRate.Infrastructure.RateLimiting;

/// <summary>
/// Loads and caches embedded Redis Lua scripts from the Infrastructure assembly.
/// </summary>
public static class LuaScriptLoader
{
    private static readonly Assembly CurrentAssembly = typeof(LuaScriptLoader).Assembly;
    private static readonly ConcurrentDictionary<string, string> ScriptCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Resource name of the atomic Sliding Window Counter Lua script.
    /// </summary>
    public const string SlidingWindowCounterResource =
        "AegisRate.Infrastructure.RateLimiting.Scripts.sliding_window_counter.lua";

    /// <summary>
    /// Loads the text content of an embedded Lua script by its manifest resource name.
    /// </summary>
    /// <param name="resourceName">The fully qualified embedded resource name.</param>
    /// <returns>The Lua script source text.</returns>
    public static string Load(string resourceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);

        return ScriptCache.GetOrAdd(resourceName, name =>
        {
            using var stream = CurrentAssembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Embedded Lua script resource '{name}' was not found.");

            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
    }
}
