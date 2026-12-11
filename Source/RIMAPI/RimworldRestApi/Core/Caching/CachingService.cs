// CachingService.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using RIMAPI.Models;
using Verse;
using RIMAPI.Http;

namespace RIMAPI.Core
{
    public class CachingService : ICachingService, IDisposable
    {
        /// <summary>
        /// Current game tick, or 0 at the main menu (Find.TickManager throws when no game is loaded).
        /// </summary>
        private static int CurrentGameTick => Current.Game?.tickManager?.TicksGame ?? 0;

        private class CacheEntry
        {
            public object Value { get; set; }
            public DateTime Created { get; set; }
            public DateTime LastAccessed { get; set; }
            public DateTime? AbsoluteExpiration { get; set; }
            public TimeSpan? SlidingExpiration { get; set; }
            public CachePriority Priority { get; set; }
            public CacheExpirationType ExpirationType { get; set; }
            public int GameTickAdded { get; set; }
            public int? GameTickExpiration { get; set; }

            public int HitCount { get; set; }
        }

        // Generic Property Setter Cache
        private static class PropertySetterCache
        {
            private static readonly Dictionary<string, Delegate> _setters =
                new Dictionary<string, Delegate>();
            private static readonly object _lock = new object();

            public static Action<TTarget, TValue> GetSetter<TTarget, TValue>(string propertyName)
            {
                var cacheKey =
                    $"{typeof(TTarget).FullName}.{propertyName}<{typeof(TValue).FullName}>";

                lock (_lock)
                {
                    if (!_setters.TryGetValue(cacheKey, out var setter))
                    {
                        // Create compiled expression for high-performance property setting
                        var targetParam = Expression.Parameter(typeof(TTarget), "target");
                        var valueParam = Expression.Parameter(typeof(TValue), "value");
                        var property = Expression.Property(targetParam, propertyName);
                        var assign = Expression.Assign(property, valueParam);
                        var lambda = Expression.Lambda<Action<TTarget, TValue>>(
                            assign,
                            targetParam,
                            valueParam
                        );
                        setter = lambda.Compile();
                        _setters[cacheKey] = setter;

                        LogApi.Message(
                            $"[PropertySetterCache] Created setter for {cacheKey}",
                            LoggingLevels.DEBUG
                        );
                    }

                    return (Action<TTarget, TValue>)setter;
                }
            }

            public static Func<TTarget, TValue> GetGetter<TTarget, TValue>(string propertyName)
            {
                var cacheKey =
                    $"GET_{typeof(TTarget).FullName}.{propertyName}<{typeof(TValue).FullName}>";

                lock (_lock)
                {
                    if (!_setters.TryGetValue(cacheKey, out var getter))
                    {
                        // Create compiled expression for high-performance property getting
                        var targetParam = Expression.Parameter(typeof(TTarget), "target");
                        var property = Expression.Property(targetParam, propertyName);
                        var lambda = Expression.Lambda<Func<TTarget, TValue>>(
                            property,
                            targetParam
                        );
                        getter = lambda.Compile();
                        _setters[cacheKey] = getter;

                        LogApi.Message(
                            $"[PropertySetterCache] Created getter for {cacheKey}",
                            LoggingLevels.DEBUG
                        );
                    }

                    return (Func<TTarget, TValue>)getter;
                }
            }

            public static void Clear()
            {
                lock (_lock)
                {
                    int count = _setters.Count;
                    _setters.Clear();
                    LogApi.Message(
                        $"[PropertySetterCache] Cleared {count} compiled delegates",
                        LoggingLevels.DEBUG
                    );
                }
            }

            public static int Count => _setters.Count;
        }

        // Main Cache Section
        private readonly Dictionary<string, CacheEntry> _cache = new Dictionary<string, CacheEntry>();
        private readonly LinkedList<RecentHitDetail> _recentActivity = new LinkedList<RecentHitDetail>(); // Circular buffer logic
        private const int MaxRecentActivity = 50;

        private readonly object _cacheLock = new object();
        private Game _cachedGame;
        private bool _disposed = false;
        private bool _enabled = true;

        public bool IsEnabled() => _enabled;

        // Statistics
        private int _hits = 0;
        private int _misses = 0;
        private DateTime _lastCleanup = DateTime.UtcNow;
        private int _lastCleanupTick;
        private int _compiledDelegateHits = 0;
        private int _compiledDelegateMisses = 0;
        private readonly RIMAPI_Settings _settings;

        public CachingService(RIMAPI_Settings settings)
        {
            _cachedGame = Current.Game;
            LogApi.Info("[CachingService] Initialized");
            if (Current.ProgramState == ProgramState.Playing)
            {
                _lastCleanupTick = CurrentGameTick;
            }
            else
            {
                _lastCleanupTick = 0;
            }
            _settings = settings;

            _enabled = _settings.EnableCaching;
        }

        // Public Compiled Delegate Cache API (Generic)
        public Action<TTarget, TValue> GetPropertySetter<TTarget, TValue>(string propertyName)
        {
            try
            {
                var setter = PropertySetterCache.GetSetter<TTarget, TValue>(propertyName);
                _compiledDelegateHits++;
                return setter;
            }
            catch (Exception ex)
            {
                _compiledDelegateMisses++;
                LogApi.Error(
                    $"[PropertySetterCache] Failed to get setter for {typeof(TTarget).Name}.{propertyName}<{typeof(TValue).Name}>: {ex}"
                );
                throw;
            }
        }

        public Func<TTarget, TValue> GetPropertyGetter<TTarget, TValue>(string propertyName)
        {
            try
            {
                var getter = PropertySetterCache.GetGetter<TTarget, TValue>(propertyName);
                _compiledDelegateHits++;
                return getter;
            }
            catch (Exception ex)
            {
                _compiledDelegateMisses++;
                LogApi.Error(
                    $"[PropertySetterCache] Failed to get getter for {typeof(TTarget).Name}.{propertyName}<{typeof(TValue).Name}>: {ex}"
                );
                throw;
            }
        }

        public void ClearCompiledDelegates() => PropertySetterCache.Clear();

        public int CompiledDelegateCount => PropertySetterCache.Count;

        public (int hits, int misses) GetCompiledDelegateStats() =>
            (_compiledDelegateHits, _compiledDelegateMisses);

        // Main Cache Methods
        public void Update()
        {
            lock (_cacheLock) InvalidatePreviousGame();
            var currentTick = CurrentGameTick;

            // Cleanup every 10 seconds (600 ticks at 60 TPS)
            if (currentTick - _lastCleanupTick >= 600)
            {
                _lastCleanupTick = currentTick;
                CleanupExpiredEntries();
            }
        }

        // Tick counters can go backwards or stay identical across save/load.
        // Game identity also invalidates absolute/never entries from the old colony.
        // Called under _cacheLock, including on reads before the next Update.
        private void InvalidatePreviousGame()
        {
            if (ReferenceEquals(_cachedGame, Current.Game)) return;
            _cache.Clear();
            _cachedGame = Current.Game;
            _lastCleanupTick = CurrentGameTick;
        }

        private void CleanupExpiredEntries()
        {
            lock (_cacheLock)
            {
                var expiredKeys = new List<string>();
                var now = DateTime.UtcNow;
                var currentTick = CurrentGameTick;

                foreach (var kvp in _cache)
                {
                    if (IsExpired(kvp.Value, now, currentTick))
                    {
                        expiredKeys.Add(kvp.Key);
                    }
                }

                foreach (var key in expiredKeys)
                {
                    _cache.Remove(key);
                }

                if (expiredKeys.Count > 0)
                {
                    LogApi.Message(
                        $"[Cache] Cleaned up {expiredKeys.Count} expired entries",
                        LoggingLevels.DEBUG
                    );
                }

                _lastCleanup = now;
            }
        }

        private bool IsExpired(CacheEntry entry, DateTime now, int currentTick)
        {
            switch (entry.ExpirationType)
            {
                case CacheExpirationType.Absolute:
                    return entry.AbsoluteExpiration.HasValue
                        && now >= entry.AbsoluteExpiration.Value;

                case CacheExpirationType.Sliding:
                    if (entry.SlidingExpiration.HasValue)
                    {
                        return now >= entry.LastAccessed.Add(entry.SlidingExpiration.Value);
                    }
                    return false;

                case CacheExpirationType.GameTick:
                    if (entry.GameTickExpiration.HasValue)
                    {
                        return currentTick >= entry.GameTickAdded + entry.GameTickExpiration.Value;
                    }
                    return false;

                case CacheExpirationType.Never:
                    return false;

                default:
                    return false;
            }
        }

        private void RecordActivity(string key, bool isHit)
        {
            lock (_cacheLock)
            {
                _recentActivity.AddFirst(new RecentHitDetail
                {
                    Key = key,
                    Timestamp = DateTime.UtcNow,
                    IsHit = isHit
                });

                if (_recentActivity.Count > MaxRecentActivity)
                {
                    _recentActivity.RemoveLast();
                }
            }
        }

        public bool TryGet<T>(string key, out T value)
        {
            if (!_enabled)
            {
                value = default;
                return false;
            }

            lock (_cacheLock)
            {
                InvalidatePreviousGame();
                if (_cache.TryGetValue(key, out var entry))
                {
                    if (IsExpired(entry))
                    {
                        _cache.Remove(key);
                        _misses++;
                        RecordActivity(key, false); // Expired counts as miss/re-fetch
                        value = default;
                        return false;
                    }

                    if (!(entry.Value is T) && !(entry.Value == null && default(T) is null))
                    {
                        _misses++;
                        RecordActivity(key, false);
                        value = default;
                        return false;
                    }

                    if (entry.ExpirationType == CacheExpirationType.Sliding && entry.SlidingExpiration.HasValue)
                    {
                        entry.LastAccessed = DateTime.UtcNow;
                    }

                    _hits++;
                    entry.HitCount++;
                    RecordActivity(key, true);
                    value = (T)entry.Value;
                    return true;
                }

                _misses++;
                RecordActivity(key, false);
                value = default;
                return false;
            }
        }

        public void Set<T>(
            string key,
            T value,
            TimeSpan? expiration = null,
            CachePriority priority = CachePriority.Normal
        )
        {
            if (!_enabled)
                return;

            lock (_cacheLock)
            {
                InvalidatePreviousGame();
                var now = DateTime.UtcNow;
                var entry = new CacheEntry
                {
                    Value = value,
                    Created = now,
                    LastAccessed = now,
                    Priority = priority,
                    ExpirationType = CacheExpirationType.Absolute,
                    GameTickAdded = CurrentGameTick,
                };

                if (expiration.HasValue)
                {
                    entry.AbsoluteExpiration = now.Add(expiration.Value);
                }

                _cache[key] = entry;
            }
        }

        public void SetWithExpirationType<T>(
            string key,
            T value,
            CacheExpirationType expirationType = CacheExpirationType.Absolute,
            TimeSpan? expiration = null,
            int? gameTicksExpiration = null,
            CachePriority priority = CachePriority.Normal
        )
        {
            if (!_enabled)
                return;

            lock (_cacheLock)
            {
                InvalidatePreviousGame();
                var now = DateTime.UtcNow;
                var entry = new CacheEntry
                {
                    Value = value,
                    Created = now,
                    LastAccessed = now,
                    Priority = priority,
                    ExpirationType = expirationType,
                    GameTickAdded = CurrentGameTick,
                };

                switch (expirationType)
                {
                    case CacheExpirationType.Absolute:
                        if (expiration.HasValue)
                            entry.AbsoluteExpiration = now.Add(expiration.Value);
                        break;

                    case CacheExpirationType.Sliding:
                        if (expiration.HasValue)
                            entry.SlidingExpiration = expiration.Value;
                        break;

                    case CacheExpirationType.GameTick:
                        if (gameTicksExpiration.HasValue)
                            entry.GameTickExpiration = gameTicksExpiration.Value;
                        break;

                    case CacheExpirationType.Never:
                        // No expiration
                        break;
                }

                _cache[key] = entry;
            }
        }

        public void Remove(string key)
        {
            lock (_cacheLock)
            {
                _cache.Remove(key);
            }
        }

        public ApiResult<ServerCacheResponseDto> Clear()
        {
            lock (_cacheLock)
            {
                int count = _cache.Count;
                _cache.Clear();
                LogApi.Message($"[Cache] Cleared {count} entries", LoggingLevels.DEBUG);
                return ApiResult<ServerCacheResponseDto>.Ok(new ServerCacheResponseDto
                {
                    Message = "Server cache was successfully cleared."
                });
            }
        }

        public async Task CacheAwareResponseAsync<T>(
            RimApiContext context,
            string cacheKey,
            Func<Task<ApiResult<T>>> dataFactory,
            TimeSpan? expiration = null,
            CachePriority priority = CachePriority.Normal,
            CacheExpirationType expirationType = CacheExpirationType.Absolute,
            int? gameTicksExpiration = null
        )
        {
            try
            {
                // Try to get from cache
                if (TryGet(cacheKey, out ApiResult<T> cachedResult))
                {
                    // Cache hit - return the cached ApiResult
                    // Use SendJsonResponse extension to apply query filters
                    await context.SendJsonResponse(cachedResult);
                    LogApi.Message($"[Cache] Hit for key: {cacheKey}", LoggingLevels.DEBUG);
                    return;
                }

                // Cache miss - generate data
                LogApi.Message(
                    $"[Cache] Miss for key: {cacheKey}, generating...",
                    LoggingLevels.DEBUG
                );
                var result = await dataFactory();

                // Only cache successful responses
                if (result.Success)
                {
                    SetWithExpirationType(cacheKey, result, expirationType, expiration, gameTicksExpiration, priority);
                }

                // Return response using SendJsonResponse extension to apply query filters
                await context.SendJsonResponse(result);
            }
            catch (Exception ex)
            {
                LogApi.Error($"[Cache] Error in CacheAwareResponseAsync: {ex}");
                var errorResult = ApiResult<T>.Fail($"Cache error: {ex.Message}");
                await ResponseBuilder.SendApiResult(context.Response, errorResult);
            }
        }

        public void InvalidateByPattern(string pattern)
        {
            lock (_cacheLock)
            {
                var regex = new Regex(pattern);
                var keysToRemove = _cache.Keys.Where(k => regex.IsMatch(k)).ToList();

                foreach (var key in keysToRemove)
                {
                    _cache.Remove(key);
                }

                LogApi.Info(
                    $"[Cache] Invalidated {keysToRemove.Count} entries by pattern: {pattern}"
                );
            }
        }

        public void InvalidateByPrefix(string prefix)
        {
            lock (_cacheLock)
            {
                var keysToRemove = _cache.Keys.Where(k => k.StartsWith(prefix)).ToList();

                foreach (var key in keysToRemove)
                {
                    _cache.Remove(key);
                }

                LogApi.Info(
                    $"[Cache] Invalidated {keysToRemove.Count} entries by prefix: {prefix}"
                );
            }
        }

        public void InvalidateBySuffix(string suffix)
        {
            lock (_cacheLock)
            {
                var keysToRemove = _cache.Keys.Where(k => k.EndsWith(suffix)).ToList();

                foreach (var key in keysToRemove)
                {
                    _cache.Remove(key);
                }

                LogApi.Info(
                    $"[Cache] Invalidated {keysToRemove.Count} entries by suffix: {suffix}"
                );
            }
        }

        public CacheStatistics GetStatistics(bool includeDetails = false)
        {
            lock (_cacheLock)
            {
                var stats = new CacheStatistics
                {
                    TotalEntries = _cache.Count,
                    Hits = _hits,
                    Misses = _misses,
                    MemoryUsageBytes = CalculateMemoryUsage(),
                    LastCleanup = _lastCleanup,
                    CompiledDelegateCount = CompiledDelegateCount,
                    CompiledDelegateHits = _compiledDelegateHits,
                    CompiledDelegateMisses = _compiledDelegateMisses,
                    Entries = new List<CacheEntryDetail>(),
                    RecentActivity = new List<RecentHitDetail>(_recentActivity)
                };

                if (includeDetails)
                {
                    var now = DateTime.UtcNow;
                    var currentTick = CurrentGameTick;

                    foreach (var kvp in _cache)
                    {
                        var entry = kvp.Value;
                        double remaining = 0;

                        if (entry.AbsoluteExpiration.HasValue)
                        {
                            remaining = (entry.AbsoluteExpiration.Value - now).TotalSeconds;
                        }
                        else if (entry.GameTickExpiration.HasValue)
                        {
                            // Estimate based on 60 TPS
                            int ticksLeft = (entry.GameTickAdded + entry.GameTickExpiration.Value) - currentTick;
                            remaining = ticksLeft / 60.0;
                        }
                        else if (entry.SlidingExpiration.HasValue)
                        {
                            remaining = (entry.LastAccessed.Add(entry.SlidingExpiration.Value) - now).TotalSeconds;
                        }

                        stats.Entries.Add(new CacheEntryDetail
                        {
                            Key = kvp.Key,
                            Type = entry.Value?.GetType().Name ?? "null",
                            Created = entry.Created,
                            LastAccessed = entry.LastAccessed,
                            AbsoluteExpiration = entry.AbsoluteExpiration,
                            RemainingSeconds = remaining > 0 ? remaining : 0,
                            Hits = entry.HitCount,
                            EstimatedSize = EstimateObjectSize(entry.Value),
                            Priority = entry.Priority.ToString()
                        });
                    }

                    // Sort entries by remaining time (most urgent first) or created time
                    stats.Entries.Sort((a, b) => a.RemainingSeconds.CompareTo(b.RemainingSeconds));
                }

                return stats;
            }
        }

        public ApiResult<ServerCacheResponseDto> SetEnabled(bool enabled)
        {
            if (_enabled != enabled)
            {
                _enabled = enabled;
                if (!enabled)
                {
                    Clear();
                    ClearCompiledDelegates();
                }
                LogApi.Info($"[Cache] Caching {(enabled ? "enabled" : "disabled")}");
                return ApiResult<ServerCacheResponseDto>.Ok(new ServerCacheResponseDto
                {
                    Message = $"Server caching service was successfully {(enabled ? "enabled" : "disabled")}."
                });
            }

            return ApiResult<ServerCacheResponseDto>.Fail(
                $"Server caching service is already {(enabled ? "enabled" : "disabled")}."
            );
        }

        public void Trim(CachePriority? priority = null)
        {
            lock (_cacheLock)
            {
                if (priority.HasValue)
                {
                    // Remove entries with priority lower than specified
                    var keysToRemove = _cache
                        .Where(kvp => kvp.Value.Priority < priority.Value)
                        .Select(kvp => kvp.Key)
                        .ToList();

                    foreach (var key in keysToRemove)
                    {
                        _cache.Remove(key);
                    }

                    LogApi.Info(
                        $"[Cache] Trimmed {keysToRemove.Count} entries with priority < {priority}"
                    );
                }
                else
                {
                    // Simple LRU-like cleanup: remove 20% of oldest entries
                    var entries = _cache.OrderBy(kvp => kvp.Value.LastAccessed).ToList();
                    var toRemove = entries.Take(entries.Count / 5).Select(kvp => kvp.Key).ToList();

                    foreach (var key in toRemove)
                    {
                        _cache.Remove(key);
                    }

                    LogApi.Info($"[Cache] Trimmed {toRemove.Count} oldest entries");
                }
            }
        }

        private bool IsExpired(CacheEntry entry)
        {
            var now = DateTime.UtcNow;
            var currentTick = CurrentGameTick;
            return IsExpired(entry, now, currentTick);
        }

        private long CalculateMemoryUsage()
        {
            // Rough estimation
            return _cache.Sum(kvp =>
                System.Text.Encoding.UTF8.GetByteCount(kvp.Key) + EstimateObjectSize(kvp.Value)
            );
        }

        private long EstimateObjectSize(object obj)
        {
            if (obj == null)
                return 0;

            try
            {
                var json = JsonConvert.SerializeObject(obj);
                return System.Text.Encoding.UTF8.GetByteCount(json);
            }
            catch
            {
                return 1024; // Default 1KB estimate
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Clear();
            ClearCompiledDelegates();
            LogApi.Info("[CachingService] Disposed");
        }
    }
}
