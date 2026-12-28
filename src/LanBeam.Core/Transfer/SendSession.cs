using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Protocol;

namespace LanBeam.Core.Transfer;

/// <summary>Gönderenin kontrol bağlantısı ve geçtiği yol; yol koparsa öbür yoldan yenisiyle değişir.</summary>
internal sealed class SenderControl(JsonChannel channel, DevicePath path) : IAsyncDisposable
{
    private sealed record Link(JsonChannel Channel, DevicePath Path);

    private volatile Link _link = new(channel, path);

    public JsonChannel Channel => _link.Channel;
    public DevicePath Path => _link.Path;

    public void Replace(JsonChannel channel, DevicePath path)
    {
        Link old = _link;
        _link = new Link(channel, path);
        Close(old.Channel);
    }

    /// <summary>Bağlantı bu yoldan geçiyorsa kapatır; bekleyen okuma hemen düşer.</summary>
    public void CloseIfOn(DevicePath path)
    {
        if (_link is var link && link.Path == path) Close(link.Channel);
    }

    private static void Close(JsonChannel channel) => _ = channel.CloseQuietlyAsync();

    public ValueTask DisposeAsync() => new(Channel.CloseQuietlyAsync());
}

/// <summary>Daha hızlı bir yol geldi: deneme bilerek biter, gönderim kaldığı yerden o yolla sürer.</summary>
internal sealed class BetterPathException : IOException;

/// <summary>Kabul edilmiş gönderim: yolları açar, parçaları dağıtır, alıcının mesajlarını izler. Tek kullanımlıktır.</summary>
internal sealed class SendSession : IAsyncDisposable
{
    private readonly PeerConnector _connector;
    private readonly LinkMonitor _links;
    private readonly TransferTimings _timings;
    private readonly SenderControl _control;
    private readonly DeviceInfo _target;
    private readonly Func<DeviceInfo> _latest;
    private readonly string _peerFingerprint;
    private readonly bool _peerIsMultiPath;
    private readonly AcceptMessage _accept;
    private readonly ScannedTree _tree;
    private readonly TransferHandle _handle;
    private readonly CancellationToken _ct;

    /// <summary>
    /// Oturum hangi yolla biterse bitsin akışlar da durur (aksi halde yeniden gönderim bekleyen akış
    /// sonsuza dek asılı kalır ve deneme hiç bitmez).
    /// </summary>
    private readonly CancellationTokenSource _work;
    private readonly int _streamCount;
    private readonly List<ChunkWork> _chunks;
    private readonly LaneScheduler _scheduler;
    private readonly List<SslStream> _dataStreams = [];
    private readonly List<(SendLane Lane, SslStream[] Streams)> _lanes = [];
    private readonly List<Task> _workers = [];
    private readonly object _laneGate = new();
    private readonly TaskCompletionSource<Exception> _firstFault = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Alıcının son mesajı ve diske son yazdığını bildirdiği an.</summary>
    private long _lastControlAt = Stopwatch.GetTimestamp(), _lastStoredAt = Stopwatch.GetTimestamp();

    /// <param name="latest">Cihazın keşifteki güncel hali; yolları aktarım sürerken değişebilir.</param>
    public SendSession(PeerConnector connector, LinkMonitor links, TransferTimings timings, SenderControl control,
        DeviceInfo target, Func<DeviceInfo> latest, string peerFingerprint, bool peerIsMultiPath, AcceptMessage accept, ScannedTree tree,
        TransferHandle handle, CancellationToken ct)
    {
        (_connector, _links, _timings, _control) = (connector, links, timings, control);
        (_target, _latest, _peerFingerprint, _peerIsMultiPath, _accept) = (target, latest, peerFingerprint, peerIsMultiPath, accept);
        (_tree, _handle, _ct) = (tree, handle, ct);
        _work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _streamCount = Math.Clamp(accept.StreamCount, 1, 8);
        // Resume: alıcının elindeki parçalar atlanır.
        _chunks = ChunkPlanner.Plan(tree.Files, accept.CompletedChunks?.ToDictionary(kv => kv.Key, kv => kv.Value.ToHashSet()));
        _scheduler = new LaneScheduler(_chunks, _streamCount);
    }

    /// <param name="deadPaths">Bu denemede bağlanılamamış yollar; yeniden denenmez.</param>
    /// <returns>Aktarım bitti ya da alıcı iptal etti; sonuç handle'dadır. Diğer bitişler hata fırlatır.</returns>
    public async Task RunAsync(IEnumerable<DevicePath> deadPaths, PathMode mode)
    {
        _handle.SetBytes(_tree.TotalBytes - _chunks.Sum(c => (long)c.Length));
        _handle.SetState(TransferState.Transferring);

        await OpenLanesAsync(deadPaths, mode).ConfigureAwait(false);
        StartWorkers();

        // Bir akış hata verirse (ör. kaynak dosya değişti) alıcı onun bitiş işaretini sonsuza dek
        // bekler; bu yüzden mesajlarla birlikte akışlar da izlenir ve ilk hata transferi sonlandırır.
        Task<ReceivedMessage?> pending = _control.Channel.ReceiveAsync(_ct);
        Task? reasonDeadline = null;
        while (true)
        {
            Task<ReceivedMessage?> next = pending.WaitAsync(CanReattach ? _timings.PathStall : _timings.PeerSilence, _ct);
            if (reasonDeadline is null)
                await Task.WhenAny(next, _firstFault.Task).ConfigureAwait(false);
            if (_firstFault.Task.IsCompleted)
            {
                Exception fault = await _firstFault.Task.ConfigureAwait(false);
                // Ağ hatasında asıl neden (alıcı iptal etti, diski doldu, transfer bitti) kontrol
                // kanalından gelir: kopma sayıp yeniden bağlanmadan önce kısa süre onu bekle.
                reasonDeadline ??= Task.Delay(fault is IOException and not (PathLostException or BetterPathException) ? _timings.ReasonGrace : TimeSpan.Zero, _ct);
                await Task.WhenAny(next, reasonDeadline).ConfigureAwait(false);
                if (fault is not IOException || !next.IsCompleted)
                    ExceptionDispatchInfo.Throw(fault);
            }

            ReceivedMessage msg;
            try
            {
                msg = await next.ConfigureAwait(false)
                      ?? throw new IOException().Because(TransferFailureCode.ConnectionLost);
            }
            catch (Exception) when (!_ct.IsCancellationRequested)
            {
                if (!await ReattachAsync().ConfigureAwait(false)) throw;
                pending = _control.Channel.ReceiveAsync(_ct);
                continue;
            }
            pending = _control.Channel.ReceiveAsync(_ct);
            Volatile.Write(ref _lastControlAt, Stopwatch.GetTimestamp());

            if (await HandleAsync(msg).ConfigureAwait(false)) return;
        }
    }

    /// <returns>true: aktarım bitti.</returns>
    private async Task<bool> HandleAsync(ReceivedMessage msg)
    {
        switch (msg.Type)
        {
            case MessageTypes.Progress:
                ProgressMessage progress = msg.As<ProgressMessage>();
                if (progress.BytesReceived > _handle.BytesTransferred) Volatile.Write(ref _lastStoredAt, Stopwatch.GetTimestamp());
                _handle.SetBytes(progress.BytesReceived);
                _handle.IsWaitingForDisk = progress.DiskWait;
                if (progress.Lanes is { } received)
                    foreach ((SendLane lane, _) in _lanes) lane.OnAcked(received.GetValueOrDefault(lane.Id));
                _handle.NotifyProgress();
                return false;

            case MessageTypes.Resend:
                _scheduler.RequestResend(msg.As<ResendMessage>().Chunks);
                return false;

            case MessageTypes.Complete:
                // Alıcıda her şey var: bitiş işaretini yollarken kopan akış artık önemsiz.
                await StopWorkersAsync().ConfigureAwait(false);
                _handle.SetBytes(_tree.TotalBytes);
                _handle.SetState(TransferState.Completed);
                return true;

            case MessageTypes.Cancel:
                _handle.SetState(TransferState.Cancelled, new(TransferFailureCode.CancelledByPeer));
                return true;

            case MessageTypes.Error:
                TransferFailure reason = TransferFailure.FromPeer(msg.As<ErrorMessage>());
                // 0.4.0 alıcı ağ kopmasını da hata diye bildirir ama önce veri akışlarını kapatır:
                // akış da koptuysa yeniden bağlanmayı dene. Yoksa hata alıcının kendisindedir
                // (ör. disk dolu), yeniden denemek çözmez.
                throw _firstFault.Task.IsCompleted
                    ? new IOException().Because(reason)
                    : new InvalidOperationException().Because(reason);

            default:
                return false;
        }
    }

    private sealed record OpenedLane(DevicePath Path, SslStream[] Streams, Exception? Error);

    /// <summary>
    /// Paralel veri akışlarını açar. Hepsi bağlanmadan veri yollanmaz: küçük dosyada alıcı ilk akışla
    /// transferi bitirip oturumu siler, geride kalan bağlantılar reddedilir.
    /// </summary>
    private async Task OpenLanesAsync(IEnumerable<DevicePath> deadPaths, PathMode mode)
    {
        // Eski alıcı tek bir akış kopunca oturumun tamamını kapatır: ona yalnız çalışan tek yoldan gidilir.
        List<DevicePath> paths = _peerIsMultiPath ? PathSelector.Select(_target.Paths.Except(deadPaths), mode) : [];
        if (paths.Count == 0) paths = [_control.Path];
        bool hasAlternative = paths.Count > 1 || paths[0] != _control.Path;

        // Ek yollara birer akış yeter (tek akış 1 GB/s'yi aşar); toplam, alıcının istediği sayıda kalır.
        int StreamsFor(int lane) => lane > 0 ? 1 : Math.Max(1, _streamCount - (paths.Count - 1));
        OpenedLane[] opened = await Task.WhenAll(paths.Select((path, i) =>
            OpenLaneAsync(path, i, StreamsFor(i), hasAlternative))).ConfigureAwait(false);
        if (hasAlternative && opened.All(o => o.Error is not null)) // kontrol bağlantısının kurulduğu yol çalışıyor
            opened = [await OpenLaneAsync(_control.Path, 0, _streamCount, hasAlternative: false).ConfigureAwait(false)];

        if (opened.All(o => o.Error is not null))
        {
            if (opened[0].Error is not IOException) ExceptionDispatchInfo.Throw(opened[0].Error!);
            _firstFault.TrySetResult(opened[0].Error!);
        }
        for (int i = 0; i < opened.Length; i++)
        {
            if (opened[i].Error is null)
                _lanes.Add((new SendLane(new TransferLane(opened[i].Path), i, _peerIsMultiPath, _work.Token), opened[i].Streams));
        }
        _handle.Lanes = _lanes.Select(l => l.Lane.Info).ToList();
    }

    /// <summary>Bir yolun bütün veri akışlarını açar; biri açılamazsa yol kullanılmaz.</summary>
    private async Task<OpenedLane> OpenLaneAsync(DevicePath path, int lane, int streams, bool hasAlternative)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        if (hasAlternative) limit.CancelAfter(_timings.ExtraPath);
        Task<SslStream>[] opening = Enumerable.Range(0, streams).Select(_ => OpenAsync()).ToArray();
        try
        {
            return new(path, await Task.WhenAll(opening).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (!_ct.IsCancellationRequested)
        {
            foreach (Task<SslStream> t in opening)
                if (t.IsCompletedSuccessfully) await t.Result.DisposeAsync().ConfigureAwait(false);
            return new(path, [], ex);
        }

        async Task<SslStream> OpenAsync()
        {
            SslStream stream = await _connector.JoinSessionAsync(_target, path, ConnectionPurpose.Data, lane,
                _peerFingerprint, _accept, limit.Token).ConfigureAwait(false);
            // Hemen kaydedilir: iptalde ya da öbür akışın hatasında da kapatılsın.
            lock (_dataStreams) _dataStreams.Add(stream);
            return stream;
        }
    }

    private void StartWorkers()
    {
        // Dağıtıcı, ilk akış iş istemeden önce hepsini tanımalı.
        var assigned = _lanes.SelectMany(l => l.Streams.Select(s => (Stream: s, Worker: _scheduler.AddWorker(l.Lane)))).ToList();
        int maxChunk = _chunks.Count > 0 ? _chunks.Max(c => c.Length) : 0;
        foreach ((SslStream stream, LaneScheduler.Worker worker) in assigned)
        {
            _workers.Add(Task.Run(async () =>
            {
                try { await SendChunksAsync(stream, worker, maxChunk).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
                {
                    DropLane(worker.Lane, ex);
                }
                catch (Exception ex) { _firstFault.TrySetResult(ex); }
            }));
        }
        _workers.Add(Task.Run(WatchLanesAsync));
        _workers.Add(Task.Run(WatchBetterPathAsync));
    }

    private async Task StopWorkersAsync()
    {
        _work.Cancel();
        try { await Task.WhenAll(_workers).ConfigureAwait(false); } catch (Exception) { }
    }

    private async Task SendChunksAsync(SslStream stream, LaneScheduler.Worker worker, int maxChunk)
    {
        CancellationToken ct = worker.Lane.Stop.Token;
        using var source = new SourceReader(_tree, maxChunk);
        while (true)
        {
            SendWork work = await _scheduler.NextAsync(worker, ct).ConfigureAwait(false);
            if (work.Chunk is { } chunk)
                await SendAsync(chunk.FileId, chunk.Offset, chunk.Length).ConfigureAwait(false);
            foreach (ChunkRef r in work.Resend ?? [])
            {
                if (r.Length is <= 0 or > ProtocolConstants.ChunkSize) // istek karşı taraftan gelir
                    throw new InvalidDataException($"Geçersiz parça isteği (fileId={r.FileId}, len={r.Length}).");
                await SendAsync(r.FileId, r.Offset, r.Length).ConfigureAwait(false);
            }
            for (int i = 0; i < work.EndMarkers; i++)
            {
                await DataFraming.SendEndOfStreamAsync(stream, ct).ConfigureAwait(false);
                worker.Lane.OnWritten(DataFraming.HeaderSize);
            }
        }

        async Task SendAsync(int fileId, long offset, int length)
        {
            Memory<byte> frame = await source.ReadFrameAsync(fileId, offset, length, ct).ConfigureAwait(false);
            await DataFraming.SendChunkAsync(stream, fileId, offset, frame, ct, worker.OnWritten).ConfigureAwait(false);
        }
    }

    /// <summary>Yerel arayüz kayboldu (kablo çekildi) ya da yol sustu: alıcıdan neden beklemek boşuna.</summary>
    private sealed class PathLostException : IOException;

    private static PathLostException PathLost(SendLane lane) =>
        new PathLostException().Because(TransferFailureCode.PathLost, lane.Info.Path.Local.Name);

    /// <summary>Yolun işi kalan yollara geçer; başka yol yoksa deneme biter ve yeniden bağlanma devralır.</summary>
    private void DropLane(SendLane lane, Exception reason)
    {
        lock (_laneGate)
        {
            if (_work.IsCancellationRequested || !lane.Info.IsUp) return;
            lane.Info.IsUp = false;
        }
        bool othersLeft = _scheduler.RemoveLane(lane);
        lane.Stop.Cancel();
        foreach (SslStream s in _lanes.Find(l => l.Lane == lane).Streams) s.Dispose();
        if (!othersLeft) _firstFault.TrySetResult(reason);
        else _control.CloseIfOn(lane.Info.Path); // öbür yoldan yenisi bağlanır
        _handle.NotifyProgress();
    }

    private async Task WatchLanesAsync()
    {
        // Loopback gibi izlenmeyen arayüz "kayboldu" sayılmasın.
        List<SendLane> watched = _lanes.Select(l => l.Lane).Where(l => _links.Contains(l.Info.Path.Local)).ToList();
        while (!_work.IsCancellationRequested)
        {
            try { await Task.Delay(_timings.Tick, _work.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            foreach (SendLane lane in watched)
                if (!_links.Contains(lane.Info.Path.Local)) DropLane(lane, PathLost(lane));

            // Alıcı hiç konuşmuyorsa sorun yolda değil kontrol bağlantısında ya da alıcıdadır.
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref _lastControlAt)) > _timings.Alive) continue;
            // Alıcının diski takılırsa hızlı yol durur, yavaş yol ise parçasını belleğe doldururken ilerliyor
            // görünür. Bir yol ancak öbürü boştayken ya da onun getirdikleri diske inerken suçludur.
            bool storing = Stopwatch.GetElapsedTime(Volatile.Read(ref _lastStoredAt)) < _timings.Alive;
            List<SendLane> live = LiveLanes();
            foreach (SendLane lane in live)
            {
                if (lane.Outstanding > 0 && Stopwatch.GetElapsedTime(lane.LastProgressAt) > _timings.PathStall &&
                    live.Any(o => o != lane && o.Info.IsUp &&
                                  (o.Outstanding == 0 || storing && Stopwatch.GetElapsedTime(o.LastProgressAt) < _timings.Alive)))
                    DropLane(lane, PathLost(lane));
            }
        }
    }

    /// <summary>
    /// Çekilen kablo geri takılınca aktarım yavaş yolda kalmasın. Yollar oturumun başında seçildiği için
    /// deneme bitirilir; yenisi en iyi yoldan bağlanır ve alıcıdaki parçaları atlar.
    /// </summary>
    private async Task WatchBetterPathAsync()
    {
        TimeSpan longestWait = TimeSpan.FromSeconds(30);
        (string, string)? candidate = null;
        long since = 0;
        TimeSpan wait = _timings.PathSettle;
        while (true)
        {
            try { await Task.Delay(_timings.Tick, _work.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            if (FindBetterPath() is not { } better) { candidate = null; continue; }
            if (candidate != Key(better))
            {
                (candidate, since, wait) = (Key(better), Stopwatch.GetTimestamp(), _timings.PathSettle);
                continue;
            }
            if (Stopwatch.GetElapsedTime(since) < wait) continue;

            bool reachable;
            try { reachable = await _connector.CanReachAsync(_target, better, _peerFingerprint, _work.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            // Bağlanırken aktarımın sonuna gelinmiş olabilir.
            if (reachable && FindBetterPath() is not null)
            {
                _firstFault.TrySetResult(new BetterPathException());
                return;
            }
            // Kablo yeni takıldıysa karşı uç birazdan hazır olur; kapalı yol ise giderek seyrek sınanır.
            (since, wait) = (Stopwatch.GetTimestamp(), wait * 2 < longestWait ? wait * 2 : longestWait);
        }
    }

    private static (string, string) Key(DevicePath path) => (path.Local.InterfaceId, path.RemoteAddress);

    /// <summary>Kullanılmayan ve kullanılanların en az iki katı hızlı yol. Eşik, Wi-Fi hızının oynamasıyla yol değiştirmeyi önler.</summary>
    private DevicePath? FindBetterPath()
    {
        List<SendLane> live = LiveLanes();
        if (live.Count == 0 || _latest().Paths is not { Count: > 0 } paths) return null;
        DevicePath best = PathSelector.Rank(paths)[0];
        if (best.Local.Kind == LinkKind.Virtual || live.Any(l => Key(l.Info.Path) == Key(best)) ||
            PathSelector.Speed(best) < 2 * live.Max(l => PathSelector.Speed(l.Info.Path))) return null;
        double secondsLeft = (_tree.TotalBytes - _handle.BytesTransferred) / Math.Max(1, live.Sum(l => l.Rate));
        return secondsLeft > _timings.WorthMoving.TotalSeconds ? best : null;
    }

    private List<SendLane> LiveLanes() => _lanes.Select(l => l.Lane).Where(l => l.Info.IsUp).ToList();

    private bool CanReattach => _lanes.Count > 1 && !_firstFault.Task.IsCompleted && LiveLanes().Count > 0;

    /// <summary>Kontrol bağlantısını sağ kalan bir yoldan yeniler; kopan yol en son denenir.</summary>
    private async Task<bool> ReattachAsync()
    {
        if (!CanReattach) return false;
        DevicePath broken = _control.Path;
        foreach (SendLane lane in LiveLanes().OrderBy(l => l.Info.Path == broken))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_ct);
            limit.CancelAfter(_timings.ExtraPath);
            try
            {
                SslStream stream = await _connector.JoinSessionAsync(_target, lane.Info.Path, ConnectionPurpose.Reattach, lane.Id,
                    _peerFingerprint, _accept, limit.Token).ConfigureAwait(false);
                _control.Replace(new JsonChannel(stream) { MaxFrameBytes = ProtocolConstants.MaxOfferFrame }, lane.Info.Path);
                if (lane.Info.IsUp) return true; // bağlanırken bu yol da kopmuş olabilir
            }
            catch (Exception) when (!_ct.IsCancellationRequested) { }
        }
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        _work.Cancel();
        foreach (SslStream s in _dataStreams)
        {
            try { await s.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
        }
        // Duraklatılınca kaynak dosyalar hemen serbest kalsın (kullanıcı taşıyabilir/düzenleyebilir).
        await StopWorkersAsync().ConfigureAwait(false);
        foreach ((SendLane lane, _) in _lanes) lane.Stop.Dispose();
        _work.Dispose();
    }
}
