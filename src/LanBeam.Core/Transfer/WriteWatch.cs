using System.Collections.Concurrent;
using System.Diagnostics;

namespace LanBeam.Core.Transfer;

/// <summary>
/// Süren disk yazmalarını izler. Önbelleği dolan SSD tek yazmayı saniyelerce bekletebilir; o sırada ağ
/// durur ve aktarım donmuş gibi görünür.
/// </summary>
internal sealed class WriteWatch
{
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(1);
    /// <summary>Dolan SSD birkaç saniyeliğine toparlanıp yeniden takılır; gösterge o aralarda gidip gelmesin.</summary>
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<long, long> _started = [];
    private long _nextId;
    private long? _lastSlow;

    public long Begin(long? now = null)
    {
        long id = Interlocked.Increment(ref _nextId);
        _started[id] = now ?? Stopwatch.GetTimestamp();
        return id;
    }

    public void End(long id) => _started.TryRemove(id, out _);

    /// <summary>Düzenli aralıkla tek iş parçacığından sorulur.</summary>
    public bool IsWaiting(long? at = null)
    {
        long now = at ?? Stopwatch.GetTimestamp();
        if (_started.Any(w => Stopwatch.GetElapsedTime(w.Value, now) >= Slow)) _lastSlow = now;
        return _lastSlow is { } last && Stopwatch.GetElapsedTime(last, now) < Hold;
    }
}
