using System.Diagnostics;
using LanBeam.Core.Network;
using LanBeam.Core.Protocol;

namespace LanBeam.Core.Transfer;

/// <summary>Gönderimin tek bir yolu: üzerindeki akışlar ve teslim durumu.</summary>
internal sealed class SendLane(TransferLane info, int id, int streams, bool acked, CancellationToken ct)
{
    private const int RateWindowMs = 2000;
    private long _sent;
    private long _acked;
    private (long At, long Bytes) _windowStart = (Stopwatch.GetTimestamp(), 0);
    private double _measured = -1;

    public TransferLane Info { get; } = info;
    public int Id { get; } = id;
    public int Streams { get; } = streams;
    public CancellationTokenSource Stop { get; } = CancellationTokenSource.CreateLinkedTokenSource(ct);

    /// <summary>Son teslim onayının ya da boşta kalınan son anın zaman damgası.</summary>
    public long LastProgressAt { get; private set; } = Stopwatch.GetTimestamp();

    /// <summary>Sokete yazılan ya da yazılmakta olan, karşı tarafın aldığı henüz bildirilmemiş bayt.</summary>
    public long Outstanding => Math.Max(0, Interlocked.Read(ref _sent) - Interlocked.Read(ref _acked));

    /// <summary>Yolun hızı (bayt/sn): ölçülen, henüz yoksa bağlantı hızından tahmin; bilinmiyorsa 0.</summary>
    public double Rate => _measured >= 0 ? Math.Max(1, _measured) : PathSelector.Speed(Info.Path) / 8.0;

    public void OnWritten(long bytes)
    {
        if (Outstanding == 0) LastProgressAt = Stopwatch.GetTimestamp();
        Interlocked.Add(ref _sent, bytes);
        if (!acked) Info.AddBytes(bytes);
    }

    public void OnAcked(long total)
    {
        long now = Stopwatch.GetTimestamp();
        if (total > Interlocked.Read(ref _acked))
        {
            Interlocked.Exchange(ref _acked, total);
            Info.SetBytes(total);
            LastProgressAt = now;
        }
        else if (Outstanding == 0) LastProgressAt = now;

        double elapsed = Stopwatch.GetElapsedTime(_windowStart.At, now).TotalMilliseconds;
        if (elapsed < RateWindowMs) return;
        // İş beklerken geçen süre yolu yavaş göstermesin: yalnız dolu pencere ölçüm sayılır.
        if (Outstanding > 0) _measured = (total - _windowStart.Bytes) * 1000 / elapsed;
        _windowStart = (now, total);
    }
}

/// <summary>Bir veri akışının şu an yapacağı iş.</summary>
internal readonly record struct SendWork(ChunkWork? Chunk, List<ChunkRef>? Resend, int EndMarkers);

/// <summary>
/// Parçaları akışlara dağıtır. Akışlar ortak kuyruktan çektiği için hızlı yol kendiliğinden daha çok
/// iş alır. Kopan yolun işi kuyruğa döner ve kalan yollar sürdürür.
/// </summary>
/// <remarks>
/// Bitiş işareti: alıcı, bütün akışlardan toplam <c>streamCount</c> işaret görünce eksik parçaları
/// ister (soket tamponunda kaybolanlar böyle bulunur). İşaretler ancak hiçbir akışta iş kalmayınca
/// gider; kopan akışınkini sağ kalan akış yollar.
/// </remarks>
internal sealed class LaneScheduler
{
    internal sealed class Worker(SendLane lane)
    {
        public SendLane Lane { get; } = lane;
        public bool Dead;
        public ChunkWork? Chunk;
        public long ChunkTakenAt;
        private long _written;

        public void OnWritten(int bytes)
        {
            Interlocked.Add(ref _written, bytes);
            Lane.OnWritten(bytes);
        }

        public void Take(ChunkWork chunk)
        {
            Chunk = chunk;
            ChunkTakenAt = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _written, 0);
        }

        /// <summary>Eldeki parçanın sokete henüz yazılmamış kısmı.</summary>
        public long Unwritten => Chunk is { } c ? Math.Max(0, c.Length - Interlocked.Read(ref _written)) : 0;
        public List<ChunkRef>? Resend;
        /// <summary>Yollanacak ve bu dalgada yollanmış bitiş işareti sayısı.</summary>
        public int MarkersDue, MarkersSent;
    }

    private readonly object _gate = new();
    private readonly Queue<ChunkWork> _queue;
    private readonly Queue<List<ChunkRef>> _resends = new();
    private readonly List<Worker> _workers = [];
    private readonly HashSet<ChunkWork> _duplicated = [];
    private readonly int _streamCount;
    private long _queuedBytes;
    private bool _firstWaveEnded;
    private TaskCompletionSource _pulse = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public LaneScheduler(IReadOnlyCollection<ChunkWork> chunks, int streamCount)
    {
        _queue = new Queue<ChunkWork>(chunks);
        _queuedBytes = chunks.Sum(c => (long)c.Length);
        _streamCount = streamCount;
    }

    public Worker AddWorker(SendLane lane)
    {
        var worker = new Worker(lane);
        lock (_gate) _workers.Add(worker);
        return worker;
    }

    public async Task<SendWork> NextAsync(Worker worker, CancellationToken ct)
    {
        while (true)
        {
            Task pulse;
            lock (_gate)
            {
                worker.Chunk = null;
                worker.Resend = null;
                if (worker.Dead) throw new OperationCanceledException();
                if (TryTake(worker) is { } work) return work;
                pulse = _pulse.Task;
            }
            // Zaman sınırı: yolların hızı değiştikçe bekleme kararı yeniden verilir.
            await Task.WhenAny(pulse, Task.Delay(250, ct)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
    }

    private SendWork? TryTake(Worker worker)
    {
        if (_queue.TryPeek(out ChunkWork next))
        {
            if (!ShouldTake(worker.Lane, next.Length)) return null;
            _queue.Dequeue();
            _queuedBytes -= next.Length;
            worker.Take(next);
            if (_queue.Count == 0) Pulse(); // bekleyenler kuyruk sonu kararlarını yeniden versin
            return new SendWork(next, null, 0);
        }

        if (!_firstWaveEnded && _workers.All(w => w.Dead || w == worker || w.Chunk is null))
        {
            _firstWaveEnded = true;
            // Her canlı akış en az bir işaret yollar; böylece sayı, bütün akışlar boşalınca tamamlanır.
            List<Worker> live = _workers.Where(w => !w.Dead).ToList();
            foreach (Worker w in live.Skip(live.Count - _streamCount)) w.MarkersDue = 1;
            live[0].MarkersDue += Math.Max(0, _streamCount - live.Count);
            Pulse();
        }

        if (worker.MarkersDue > 0)
        {
            int due = worker.MarkersDue;
            worker.MarkersDue = 0;
            worker.MarkersSent += due;
            return new SendWork(null, null, due);
        }

        if (_firstWaveEnded && worker.Lane == FastestLive() && _resends.TryDequeue(out List<ChunkRef>? resend))
        {
            worker.Resend = resend;
            worker.MarkersSent = 1;
            return new SendWork(null, resend, 1);
        }

        return FindStraggler(worker) is { } copy ? new SendWork(copy, null, 0) : null;
    }

    /// <summary>
    /// Yavaş yol, öbür yolların kalan işin tamamını bitireceği süreden sonraya sarkacak parçayı
    /// almaz; yoksa aktarımın sonu tek bir parçayı bekler.
    /// </summary>
    private bool ShouldTake(SendLane lane, int length)
    {
        double othersRate = 0;
        long othersWork = _queuedBytes;
        foreach (SendLane other in LiveLanes())
        {
            if (other == lane) continue;
            if (other.Rate <= 0) return true; // hız bilinmiyor: karşılaştırılamaz
            othersRate += other.Rate;
            othersWork += Pending(other);
        }
        if (othersRate <= 0 || lane.Rate <= 0 || lane == FastestLive()) return true;
        return (Pending(lane) + length) / lane.Rate <= othersWork / othersRate;
    }

    private long Pending(SendLane lane) =>
        lane.Outstanding + _workers.Where(w => w.Lane == lane && !w.Dead).Sum(w => w.Unwritten);

    /// <summary>
    /// Kuyruk bitti, en hızlı yol boşta: birden yavaşlayan öbür yolda bekleyen parçanın bir kopyasını
    /// da gönderir. Alıcı önce tamamlananı yazar, ikincisini atar.
    /// </summary>
    private ChunkWork? FindStraggler(Worker worker)
    {
        if (worker.Lane != FastestLive()) return null;
        foreach (Worker w in _workers)
        {
            if (w.Dead || w.Lane == worker.Lane || w.Chunk is not { } chunk || _duplicated.Contains(chunk)) continue;
            if (Stopwatch.GetElapsedTime(w.ChunkTakenAt) < TimeSpan.FromSeconds(1)) continue;
            _duplicated.Add(chunk);
            return chunk;
        }
        return null;
    }

    private IEnumerable<SendLane> LiveLanes() => _workers.Where(w => !w.Dead).Select(w => w.Lane).Distinct();

    private SendLane? FastestLive() => LiveLanes().MaxBy(l => l.Rate);

    public void RequestResend(List<ChunkRef> chunks)
    {
        lock (_gate)
        {
            // Alıcı ilk dalganın bütün işaretlerini gördü; bundan sonra dalga başına tek işaret bekler.
            foreach (Worker w in _workers) w.MarkersSent = 0;
            _resends.Enqueue(chunks);
            Pulse();
        }
    }

    /// <summary>Kopan yolun yarım işini kalan akışlara devreder. Başka yol kalmadıysa false.</summary>
    public bool RemoveLane(SendLane lane)
    {
        lock (_gate)
        {
            int markers = 0;
            foreach (Worker w in _workers.Where(w => w.Lane == lane && !w.Dead))
            {
                w.Dead = true;
                if (w.Chunk is { } chunk)
                {
                    _queue.Enqueue(chunk);
                    _queuedBytes += chunk.Length;
                }
                if (w.Resend is { } resend) _resends.Enqueue(resend);
                else markers += w.MarkersDue + w.MarkersSent;
            }
            Worker? heir = _workers.Where(w => !w.Dead).MaxBy(w => w.Lane.Rate);
            if (heir is null) return false;
            // İşaretler karşıya ulaşmamış olabilir. Fazladan işaret zararsız: alıcı yalnızca eksikleri yeniden sorar.
            heir.MarkersDue += markers;
            Pulse();
            return true;
        }
    }

    private void Pulse()
    {
        TaskCompletionSource previous = _pulse;
        _pulse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }
}
