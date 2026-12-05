using System.Collections.Concurrent;
using System.Data;

namespace MetaPonder.SharpKit.Utility;

/// <summary>
/// Smart in-memory cache — avoid repeated DB calls for same data.
///
/// No setup needed. Uses static ConcurrentDictionary (thread-safe).
///
/// USAGE:
///   // Cache dropdown for 10 minutes
///   var branches = CacheHelper.Get("branches_5",
///       () => DbExec.Default.Table("usp_BindBranch", new { InstId = 5 }),
///       minutes: 10);
///
///   // When data changes, clear specific cache
///   CacheHelper.Remove("branches_5");
///
///   // Clear all branch caches
///   CacheHelper.RemoveByPrefix("branches_");
/// </summary>
public static class CacheHelper
{
    private static readonly ConcurrentDictionary<string, CacheEntry> _cache = new();

    // Cleanup timer — removes expired entries every 5 minutes
    private static readonly Timer _cleanupTimer = new(_ =>
    {
        var now = DateTime.UtcNow;
        var expiredKeys = _cache
            .Where(kvp => kvp.Value.ExpiresAt < now)
            .Select(kvp => kvp.Key)
            .ToList();
        foreach (var key in expiredKeys)
        {
            CacheEntry removed;
            _cache.TryRemove(key, out removed!);
        }
    }, null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));

    // ═══════════════════════════════════════════════════════════
    //  GET — with auto-create (most used method)
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Get value from cache. If not found or expired, calls factory to create it.
    /// </summary>
    /// <typeparam name="T">Type of cached value</typeparam>
    /// <param name="key">Cache key (e.g., "branches_5", "states")</param>
    /// <param name="factory">Function to get data if not cached (e.g., DB call)</param>
    /// <param name="minutes">Cache duration in minutes (default 10)</param>
    /// <returns>Cached or freshly loaded value</returns>
    public static T Get<T>(string key, Func<T> factory, int minutes = 10)
    {
        if (_cache.TryGetValue(key, out var entry) && entry.ExpiresAt > DateTime.UtcNow)
            return (T)entry.Value;

        var value = factory();
        Set(key, value!, minutes);
        return value;
    }

    /// <summary>
    /// Get value from cache (async version).
    /// </summary>
    public static async Task<T> GetAsync<T>(string key, Func<Task<T>> factory, int minutes = 10)
    {
        if (_cache.TryGetValue(key, out var entry) && entry.ExpiresAt > DateTime.UtcNow)
            return (T)entry.Value;

        var value = await factory();
        Set(key, value!, minutes);
        return value;
    }

    // ═══════════════════════════════════════════════════════════
    //  SET / REMOVE
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Set a value in cache manually.
    /// </summary>
    public static void Set<T>(string key, T value, int minutes = 10)
    {
        var entry = new CacheEntry
        {
            Value = value!,
            ExpiresAt = DateTime.UtcNow.AddMinutes(minutes),
            CreatedAt = DateTime.UtcNow
        };
        _cache.AddOrUpdate(key, entry, (_, _) => entry);
    }

    /// <summary>
    /// Remove a specific key from cache.
    /// </summary>
    public static bool Remove(string key)
    {
        return _cache.TryRemove(key, out _);
    }

    /// <summary>
    /// Remove all keys that start with the given prefix.
    /// Useful when related data changes (e.g., RemoveByPrefix("branches_") clears all branch caches).
    /// </summary>
    public static int RemoveByPrefix(string prefix)
    {
        var keys = _cache.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        int removed = 0;
        foreach (var key in keys)
        {
            if (_cache.TryRemove(key, out _))
                removed++;
        }
        return removed;
    }

    /// <summary>
    /// Remove all keys that contain the given text.
    /// </summary>
    public static int RemoveByContains(string text)
    {
        var keys = _cache.Keys
            .Where(k => k.Contains(text, StringComparison.OrdinalIgnoreCase))
            .ToList();
        int removed = 0;
        foreach (var key in keys)
        {
            if (_cache.TryRemove(key, out _))
                removed++;
        }
        return removed;
    }

    /// <summary>
    /// Clear ALL cache entries.
    /// </summary>
    public static void Clear()
    {
        _cache.Clear();
    }

    // ═══════════════════════════════════════════════════════════
    //  CHECK / EXISTS
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Check if a key exists and is not expired.
    /// </summary>
    public static bool Exists(string key)
    {
        return _cache.TryGetValue(key, out var entry) && entry.ExpiresAt > DateTime.UtcNow;
    }

    /// <summary>
    /// Try to get a value without creating it.
    /// </summary>
    public static bool TryGet<T>(string key, out T? value)
    {
        if (_cache.TryGetValue(key, out var entry) && entry.ExpiresAt > DateTime.UtcNow)
        {
            value = (T)entry.Value;
            return true;
        }
        value = default;
        return false;
    }

    // ═══════════════════════════════════════════════════════════
    //  REFRESH — force reload from source
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Force refresh a cached value (re-calls factory even if cache is valid).
    /// </summary>
    public static T Refresh<T>(string key, Func<T> factory, int minutes = 10)
    {
        Remove(key);
        return Get(key, factory, minutes);
    }

    // ═══════════════════════════════════════════════════════════
    //  STATS
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Get cache statistics.
    /// </summary>
    public static CacheStats Stats()
    {
        var now = DateTime.UtcNow;
        var entries = _cache.ToArray();
        return new CacheStats
        {
            TotalItems = entries.Length,
            ActiveItems = entries.Count(e => e.Value.ExpiresAt > now),
            ExpiredItems = entries.Count(e => e.Value.ExpiresAt <= now),
            Keys = entries.Where(e => e.Value.ExpiresAt > now)
                         .Select(e => e.Key)
                         .OrderBy(k => k)
                         .ToList()
        };
    }

    // ═══════════════════════════════════════════════════════════
    //  INTERNAL
    // ═══════════════════════════════════════════════════════════

    private class CacheEntry
    {
        public object Value { get; set; } = null!;
        public DateTime ExpiresAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

/// <summary>
/// Cache statistics.
/// </summary>
public class CacheStats
{
    public int TotalItems { get; set; }
    public int ActiveItems { get; set; }
    public int ExpiredItems { get; set; }
    public List<string> Keys { get; set; } = new();
}
