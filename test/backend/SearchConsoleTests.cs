using System.Collections.Concurrent;

namespace EcomcxSeo.Tests;

public class SearchConsoleTests
{
    [Fact]
    public void CacheDropsExpiredThenSoonestEntriesPastTheLimit()
    {
        var cache = new ConcurrentDictionary<string, DateTimeOffset>();
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 150; i++) cache[$"old{i}"] = now.AddMinutes(-1);
        for (var i = 0; i < 300; i++) SearchConsole.Remember(cache, $"k{i}", now.AddMinutes(i + 1), x => x);
        Assert.Equal(200, cache.Count);
        Assert.DoesNotContain(cache.Keys, k => k.StartsWith("old"));
        Assert.True(cache.ContainsKey("k299"));
        Assert.False(cache.ContainsKey("k0"));
    }
}
