namespace LanBeam.Core.Security;

/// <summary>
/// PIN tahminini ve PIN penceresi selini sınırlar. IP başına aynı anda tek eşleştirme ve kısa bekleme vardır;
/// art arda başarısız eşleştirmelerde bekleme IP'den bağımsız olarak katlanır (LAN'da IP ve sertifika değiştirmek bedava).
/// </summary>
internal sealed class PairingThrottle(TimeProvider clock)
{
    public static readonly TimeSpan IpCooldown = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);
    private const int FreeFailures = 3;

    private readonly object _gate = new();
    private readonly HashSet<string> _active = [];
    private readonly Dictionary<string, long> _lastByIp = [];
    private int _failures;
    private long _last;

    /// <summary>Başlayan her eşleştirme başaramadığı sürece başarısız sayılır: yarıda kesmek ya da paralel açmak sayacı atlatmaz.</summary>
    /// <param name="wait">Reddedildiyse beklenmesi gereken süre. Reddedilen istek bekleyişi uzatmaz.</param>
    public bool TryStart(string ip, out TimeSpan wait)
    {
        lock (_gate)
        {
            wait = _lastByIp.TryGetValue(ip, out long last) ? IpCooldown - clock.GetElapsedTime(last) : TimeSpan.Zero;
            if (_failures >= FreeFailures)
            {
                TimeSpan backoff = IpCooldown * Math.Pow(2, Math.Min(_failures - FreeFailures + 1, 10));
                TimeSpan left = (backoff < MaxBackoff ? backoff : MaxBackoff) - clock.GetElapsedTime(_last);
                if (left > wait) wait = left;
            }
            if (_active.Contains(ip) && wait < IpCooldown) wait = IpCooldown;
            if (wait > TimeSpan.Zero) return false;

            _active.Add(ip);
            _failures++;
            _last = clock.GetTimestamp();
            return true;
        }
    }

    public void Finish(string ip, bool succeeded)
    {
        lock (_gate)
        {
            _active.Remove(ip);
            _last = _lastByIp[ip] = clock.GetTimestamp();
            if (succeeded) _failures = 0;
        }
    }
}
