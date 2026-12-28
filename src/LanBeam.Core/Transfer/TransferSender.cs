using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Protocol;
using LanBeam.Core.Security;
using Microsoft.Win32.SafeHandles;

namespace LanBeam.Core.Transfer;

/// <summary>Gönderen tarafın tüm akışı: bağlan → (gerekirse eşleş) → teklif → paralel veri gönderimi.</summary>
public sealed class TransferSender
{
    private readonly X509Certificate2 _certificate;
    private readonly string _ownFingerprint;
    private readonly TrustedDeviceStore _trust;
    private readonly string _deviceId;
    private readonly Func<string> _deviceName;
    private readonly Func<PathMode> _pathMode;
    private readonly LinkMonitor _links;

    public TransferSender(X509Certificate2 certificate, string ownFingerprint,
        TrustedDeviceStore trust, string deviceId, Func<string> deviceName, Func<PathMode> pathMode, LinkMonitor links)
    {
        _pathMode = pathMode;
        _links = links;
        _certificate = certificate;
        _ownFingerprint = ownFingerprint;
        _trust = trust;
        _deviceId = deviceId;
        _deviceName = deviceName;
    }

    private const int MaxReconnectAttempts = 6;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Bir yol bu sürede bağlanamazsa sıradaki de denenmeye başlar.</summary>
    private static readonly TimeSpan PathStagger = TimeSpan.FromSeconds(1.5);

    /// <summary>Başka çalışan yol varken bir yola bağlanmak için verilen süre.</summary>
    private static readonly TimeSpan ExtraPathTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Öbür yol sağlamken bu kadar süre hiçbir şey teslim etmeyen yol kopmuş sayılır (çekilen kablo RST üretmez).</summary>
    private static readonly TimeSpan PathStallTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Alıcı 500 ms'de bir ilerleme yollar; bu kadar sessizlik uyuyan/kopan karşı taraf demektir.</summary>
    private static readonly TimeSpan PeerSilenceTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Veri akışı koptuğunda alıcının nedeni (iptal, disk dolu, bitti) bildirmesi için beklenen süre.</summary>
    private static readonly TimeSpan ReasonGrace = TimeSpan.FromSeconds(3);

    /// <summary>Kaynak dosya okunamadı (kilitli, izin yok, disk çıkarıldı): ağ sorunu değil, yeniden bağlanmak çözmez.</summary>
    private sealed class SourceReadException(string relativePath, Exception inner)
        : Exception($"Dosya okunamadı ({relativePath}): {inner.Message}", inner);

    /// <summary>Yerel arayüz kayboldu (kablo çekildi): alıcıdan neden beklemek boşuna.</summary>
    private sealed class PathLostException(string name) : IOException($"Bağlantı yolu koptu: {name}");

    private sealed record Connection(SslStream Stream, string PeerFingerprint, DevicePath Path);

    /// <summary>
    /// Gönderimin tüm ömrü. Alıcı kabul ettikten sonra bağlantı koparsa kendiliğinden yeniden
    /// bağlanır; alıcı tamamlanan parçaları bildirdiği için kalan kısımdan devam edilir. Duraklatma
    /// da aynı yolu kullanır: bağlantılar kapanır, Resume() ile yeni bağlantı kurulur.
    /// </summary>
    /// <param name="target">Her denemede güncel adres (DHCP ile IP değişmiş olabilir).</param>
    public async Task RunAsync(Func<DeviceInfo> target, ScannedTree tree, ISendInteraction interaction,
        TransferHandle handle)
    {
        bool everAccepted = false;
        int failures = 0;

        while (true)
        {
            CancellationToken attempt = handle.BeginAttempt();
            long bytesBefore = handle.BytesTransferred;
            try
            {
                if (everAccepted)
                    EnsureSourcesUnchanged(tree);
                await AttemptAsync(target(), tree, interaction, handle, attempt, () => everAccepted = true)
                    .ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (handle.CancellationToken.IsCancellationRequested)
            {
                handle.SetState(TransferState.Cancelled, "Transfer iptal edildi.");
                return;
            }
            catch (Exception ex) when (attempt.IsCancellationRequested || ex is SourceReadException ||
                                       (everAccepted && IsTransient(ex)))
            {
                if (handle.BytesTransferred > bytesBefore)
                    failures = 0; // ilerleme oldu: ara sıra kopan uzun transfer sınırı tüketmesin
                try
                {
                    if (attempt.IsCancellationRequested) // Pause()
                        await handle.PauseUntilResumedAsync(null).ConfigureAwait(false);
                    else if (ex is SourceReadException || ++failures > MaxReconnectAttempts)
                        await handle.PauseUntilResumedAsync(ex.Message).ConfigureAwait(false);
                    else
                    {
                        handle.SetState(TransferState.Reconnecting, ex.Message);
                        await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 << failures)), handle.CancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }
                    failures = 0;
                }
                catch (OperationCanceledException)
                {
                    handle.SetState(TransferState.Cancelled, "Transfer iptal edildi.");
                    return;
                }
            }
            catch (Exception ex)
            {
                handle.SetState(TransferState.Failed, ex.Message);
                return;
            }
        }
    }

    /// <summary>Devamdan önce: değişen kaynak, alıcıdaki eski parçalarla birleşip bozuk dosya üretmesin.</summary>
    private static void EnsureSourcesUnchanged(ScannedTree tree)
    {
        foreach (FileEntry f in tree.Files)
        {
            EnsureUnchanged(f, tree.LocalPathsByFileId[f.Id]);
        }
    }

    private static void EnsureUnchanged(FileEntry f, string localPath)
    {
        var info = new FileInfo(localPath);
        if (!info.Exists || info.Length != f.Size || info.LastWriteTimeUtc.Ticks != f.Modified)
            throw new InvalidDataException($"Kaynak dosya transfer sırasında değişti; yeniden gönderin: {f.RelativePath}");
    }

    private static bool IsTransient(Exception ex) =>
        ex is IOException or SocketException or TimeoutException or AuthenticationException;

    private async Task AttemptAsync(DeviceInfo target, ScannedTree tree, ISendInteraction interaction,
        TransferHandle handle, CancellationToken ct, Action onAccepted)
    {
        var dataStreams = new List<SslStream>();
        var workers = new List<Task>();
        var lanes = new List<SendLane>();
        JsonChannel? channel = null;
        // Deneme hangi yolla biterse bitsin veri akışları da durur (aksi halde yeniden gönderim
        // bekleyen akış sonsuza dek asılı kalır ve deneme hiç bitmez).
        using var workCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        async Task StopWorkersAsync()
        {
            workCts.Cancel();
            try { await Task.WhenAll(workers).ConfigureAwait(false); } catch (Exception) { }
        }

        try
        {
            handle.SetState(TransferState.Connecting);

            var deadPaths = new List<DevicePath>();
            (SslStream control, string peerFp, DevicePath controlPath) =
                await ConnectAnyAsync(target, deadPaths, ct).ConfigureAwait(false);
            channel = new JsonChannel(control);

            await channel.SendAsync(MessageTypes.Hello, new HelloMessage(
                ProtocolConstants.ProtocolVersion, ConnectionPurpose.Control, _deviceId, _deviceName(), MultiPath: true,
                Pairing: ProtocolConstants.PairingVersion), ct)
                .ConfigureAwait(false);

            ReceivedMessage ack = await ReceiveOrThrowAsync(channel, ct).ConfigureAwait(false);
            if (ack.Type == MessageTypes.Error)
                throw new InvalidOperationException(ack.As<ErrorMessage>().Message);
            if (ack.Type != MessageTypes.HelloAck)
                throw new InvalidDataException($"Beklenmeyen yanıt: {ack.Type}");
            HelloAckMessage ackBody = ack.As<HelloAckMessage>();

            // Adres bu arada (DHCP) başka bir cihaza geçmiş olabilir; o da eşleşmişse sormadan alırdı.
            if (ackBody.DeviceId != target.DeviceId)
                throw new IOException($"'{target.Name}' adresinde başka bir cihaz yanıt verdi: '{ackBody.DeviceName}'.");

            // Sabitlenmiş kimlik kontrolü: bu cihazla daha önce eşleştiysek parmak izi değişemez.
            TrustedDevice? known = _trust.FindByDeviceId(ackBody.DeviceId);
            if (known is not null &&
                !string.Equals(known.CertFingerprint, peerFp, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"'{ackBody.DeviceName}' cihazının kimliği değişmiş görünüyor. Güvenlik nedeniyle " +
                    "transfer engellendi. Cihaz yeniden kurulduysa güvenilir listeden silip tekrar eşleştirin.");
            }

            bool theyTrustUs = ackBody.Trusted;
            bool weTrustThem = _trust.IsTrusted(peerFp);

            if (!(theyTrustUs && weTrustThem) && ackBody.Pairing < ProtocolConstants.PairingVersion)
                throw new InvalidOperationException(
                    $"'{ackBody.DeviceName}' güvenli eşleştirmeyi desteklemeyen eski bir LanBeam kullanıyor. " +
                    "İki cihazı da LanBeam 0.5.0'a güncelleyin.");

            if (!theyTrustUs)
            {
                // Eşleştirmeyi alıcı başlatır.
                handle.SetState(TransferState.Pairing);
                await RunSenderPairingAsync(channel, peerFp, ackBody, interaction, ct).ConfigureAwait(false);
            }
            else if (!weTrustThem)
            {
                handle.SetState(TransferState.Pairing);
                await channel.SendAsync(MessageTypes.PairingRequired, ct).ConfigureAwait(false);
                await RunSenderPairingAsync(channel, peerFp, ackBody, interaction, ct).ConfigureAwait(false);
            }

            // Yarım kalan çok dosyalı transferde Accept'teki devam listesi 2 MB'ı aşabilir; karşı
            // taraf artık güvenilir.
            channel.MaxFrameBytes = ProtocolConstants.MaxOfferFrame;

            // Teklif
            handle.SetState(TransferState.WaitingApproval);
            var offer = new TransferOffer(
                TransferId: handle.Id,
                DisplayName: tree.DisplayName,
                TotalBytes: tree.TotalBytes,
                FileCount: tree.Files.Count,
                Files: tree.Files,
                EmptyDirectories: tree.EmptyDirectories);
            await channel.SendAsync(MessageTypes.Offer, offer, ct).ConfigureAwait(false);

            ReceivedMessage decision = await ReceiveOrThrowAsync(channel, ct).ConfigureAwait(false);
            if (decision.Type == MessageTypes.Reject)
            {
                handle.SetState(TransferState.Rejected, decision.As<RejectMessage>().Reason);
                return;
            }
            if (decision.Type != MessageTypes.Accept)
                throw new InvalidDataException($"Beklenmeyen yanıt: {decision.Type}");

            AcceptMessage accept = decision.As<AcceptMessage>();
            int streamCount = Math.Clamp(accept.StreamCount, 1, 8);
            onAccepted();

            // Resume: alıcının elindeki parçaları atla.
            Dictionary<int, HashSet<int>>? completed = accept.CompletedChunks?
                .ToDictionary(kv => kv.Key, kv => kv.Value.ToHashSet());
            List<ChunkWork> chunks = ChunkPlanner.Plan(tree.Files, completed);

            long skippedBytes = tree.TotalBytes - chunks.Sum(c => (long)c.Length);
            handle.SetBytes(skippedBytes);
            handle.SetState(TransferState.Transferring);

            // Eski alıcı tek bir akış kopunca oturumun tamamını kapatır: ona yalnız çalışan tek yoldan gidilir.
            List<DevicePath> paths = ackBody.MultiPath
                ? PathSelector.Select(target.Paths.Except(deadPaths), _pathMode()) : [];
            if (paths.Count == 0) paths = [controlPath];

            // Paralel veri akışları. Hepsi bağlanmadan veri yollama: küçük dosyada alıcı ilk akışla
            // transferi bitirip oturumu siler, geride kalan bağlantılar reddedilir.
            var firstFault = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Ek yollara birer akış yeter (tek akış 1 GB/s'yi aşar); toplam, alıcının istediği sayıda kalır.
            int StreamsFor(int lane) => lane > 0 ? 1 : Math.Max(1, streamCount - (paths.Count - 1));
            (SslStream[] Streams, Exception? Error)[] opened = await Task.WhenAll(paths.Select((path, i) =>
                OpenLaneAsync(target, path, i, StreamsFor(i), peerFp, accept,
                    hasAlternative: paths.Count > 1 || paths[0] != controlPath, ct))).ConfigureAwait(false);
            if (opened.All(o => o.Error is not null) && (paths.Count > 1 || paths[0] != controlPath))
            {
                paths = [controlPath]; // kontrol bağlantısının kurulduğu yol çalışıyor
                opened = [await OpenLaneAsync(target, controlPath, 0, streamCount, peerFp, accept, hasAlternative: false, ct).ConfigureAwait(false)];
            }
            dataStreams.AddRange(opened.SelectMany(o => o.Streams));
            if (opened.All(o => o.Error is not null))
            {
                if (opened[0].Error is not IOException) ExceptionDispatchInfo.Throw(opened[0].Error!);
                firstFault.TrySetResult(opened[0].Error!);
            }

            var scheduler = new LaneScheduler(chunks, streamCount);
            var laneGate = new object();
            for (int i = 0; i < opened.Length; i++)
            {
                if (opened[i].Error is null)
                    lanes.Add(new SendLane(new TransferLane(paths[i]), i, opened[i].Streams.Length, ackBody.MultiPath, workCts.Token));
            }
            bool multiPath = lanes.Count > 1;
            handle.Lanes = lanes.Select(l => l.Info).ToList();
            long lastControlAt = Stopwatch.GetTimestamp();

            int maxChunk = chunks.Count > 0 ? chunks.Max(c => c.Length) : 0;
            var assigned = lanes.SelectMany(l => opened[l.Id].Streams.Select(stream => (stream, l, worker: scheduler.AddWorker(l)))).ToList();
            foreach ((SslStream dataStream, SendLane lane, LaneScheduler.Worker worker) in assigned)
            {
                workers.Add(Task.Run(async () =>
                {
                    try { await RunDataWorkerAsync(dataStream, tree, scheduler, worker, maxChunk, lane.Stop.Token).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
                    {
                        DropLane(lane, ex);
                    }
                    catch (Exception ex) { firstFault.TrySetResult(ex); }
                }));
            }
            workers.Add(Task.Run(WatchLanesAsync));

            // Kontrol döngüsü: ilerleme/yeniden gönderim/sonuç mesajları. Bir akış hata verirse
            // (ör. kaynak dosya değişti) alıcı onun bitiş işaretini sonsuza dek bekler; bu yüzden
            // akışlar da izlenir ve ilk hata transferi sonlandırır.
            Task<ReceivedMessage?> pending = channel.ReceiveAsync(ct);
            Task? reasonDeadline = null;
            while (true)
            {
                Task<ReceivedMessage?> next = pending.WaitAsync(CanReattach() ? PathStallTimeout : PeerSilenceTimeout, ct);
                if (reasonDeadline is null)
                    await Task.WhenAny(next, firstFault.Task).ConfigureAwait(false);
                if (firstFault.Task.IsCompleted)
                {
                    Exception fault = await firstFault.Task.ConfigureAwait(false);
                    // Ağ hatasında asıl neden (alıcı iptal etti, diski doldu, transfer bitti) kontrol
                    // kanalından gelir: kopma sayıp yeniden bağlanmadan önce kısa süre onu bekle.
                    reasonDeadline ??= Task.Delay(fault is IOException and not PathLostException ? ReasonGrace : TimeSpan.Zero, ct);
                    await Task.WhenAny(next, reasonDeadline).ConfigureAwait(false);
                    if (fault is not IOException || !next.IsCompleted)
                        ExceptionDispatchInfo.Throw(fault);
                }

                ReceivedMessage msg;
                try
                {
                    msg = await next.ConfigureAwait(false)
                          ?? throw new IOException("Bağlantı beklenmedik şekilde kapandı.");
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    if (await ReattachAsync().ConfigureAwait(false))
                    {
                        pending = channel.ReceiveAsync(ct);
                        continue;
                    }
                    if (ex is TimeoutException)
                        throw new TimeoutException("Alıcı yanıt vermiyor (uyku ya da ağ kopması).");
                    throw;
                }
                pending = channel.ReceiveAsync(ct);
                Volatile.Write(ref lastControlAt, Stopwatch.GetTimestamp());

                switch (msg.Type)
                {
                    case MessageTypes.Progress:
                        ProgressMessage progress = msg.As<ProgressMessage>();
                        handle.SetBytes(progress.BytesReceived);
                        foreach (SendLane lane in lanes)
                            if (progress.Lanes is not null) lane.OnAcked(progress.Lanes.GetValueOrDefault(lane.Id));
                        handle.NotifyProgress();
                        break;

                    case MessageTypes.Resend:
                        scheduler.RequestResend(msg.As<ResendMessage>().Chunks);
                        break;

                    case MessageTypes.Complete:
                        // Alıcıda her şey var: bitiş işaretini yollarken kopan akış artık önemsiz.
                        await StopWorkersAsync().ConfigureAwait(false);
                        handle.SetBytes(tree.TotalBytes);
                        handle.SetState(TransferState.Completed);
                        return;

                    case MessageTypes.Cancel:
                        handle.SetState(TransferState.Cancelled, "Alıcı transferi iptal etti.");
                        return;

                    case MessageTypes.Error:
                        string reason = msg.As<ErrorMessage>().Message;
                        // 0.4.0 alıcı ağ kopmasını da hata diye bildirir ama önce veri akışlarını kapatır:
                        // akış da koptuysa yeniden bağlanmayı dene.
                        if (firstFault.Task.IsCompleted)
                            throw new IOException(reason);
                        // Alıcının kendi hatası (ör. disk dolu): yeniden denemek çözmez.
                        throw new InvalidOperationException(reason);
                }
            }

            // Yolun işi kalan yollara geçer; başka yol yoksa deneme biter ve yeniden bağlanma devralır.
            void DropLane(SendLane lane, Exception reason)
            {
                lock (laneGate)
                {
                    if (workCts.IsCancellationRequested || !lane.Info.IsUp) return;
                    lane.Info.IsUp = false;
                }
                bool othersLeft = scheduler.RemoveLane(lane);
                lane.Stop.Cancel();
                foreach (SslStream s in opened[lane.Id].Streams) s.Dispose();
                if (!othersLeft) firstFault.TrySetResult(reason);
                else if (lane.Info.Path == controlPath) _ = channel.DisposeAsync(); // okuma hemen düşer, öbür yoldan bağlanılır
                handle.NotifyProgress();
            }

            async Task WatchLanesAsync()
            {
                // Loopback gibi izlenmeyen arayüz "kayboldu" sayılmasın.
                List<SendLane> watched = lanes.Where(l => _links.Contains(l.Info.Path.Local)).ToList();
                while (!workCts.IsCancellationRequested)
                {
                    try { await Task.Delay(500, workCts.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }

                    foreach (SendLane lane in watched)
                        if (!_links.Contains(lane.Info.Path.Local)) DropLane(lane, new PathLostException(lane.Info.Path.Local.Name));

                    // Alıcı hiç konuşmuyorsa sorun yolda değil kontrol bağlantısında ya da alıcıdadır.
                    if (Stopwatch.GetElapsedTime(Volatile.Read(ref lastControlAt)) > TimeSpan.FromSeconds(2)) continue;
                    List<SendLane> live = lanes.Where(l => l.Info.IsUp).ToList();
                    foreach (SendLane lane in live)
                    {
                        // Alıcının diski yavaşsa hiçbir yol ilerlemez; yalnız öbürü ilerlerken ya da boştayken bu yol suçludur.
                        if (lane.Outstanding > 0 && Stopwatch.GetElapsedTime(lane.LastProgressAt) > PathStallTimeout &&
                            live.Any(o => o != lane && o.Info.IsUp &&
                                          (o.Outstanding == 0 || Stopwatch.GetElapsedTime(o.LastProgressAt) < TimeSpan.FromSeconds(2))))
                            DropLane(lane, new TimeoutException("Bağlantı yolu yanıt vermiyor."));
                    }
                }
            }

            bool CanReattach() => multiPath && !firstFault.Task.IsCompleted && lanes.Any(l => l.Info.IsUp);

            async Task<bool> ReattachAsync()
            {
                if (!CanReattach()) return false;
                foreach (SendLane lane in lanes.Where(l => l.Info.IsUp).OrderBy(l => l.Info.Path == controlPath).ToList())
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    limit.CancelAfter(ExtraPathTimeout);
                    try
                    {
                        SslStream stream = await OpenSessionStreamAsync(target, lane.Info.Path, ConnectionPurpose.Reattach, lane.Id,
                            peerFp, accept, limit.Token).ConfigureAwait(false);
                        JsonChannel old = channel;
                        channel = new JsonChannel(stream) { MaxFrameBytes = ProtocolConstants.MaxOfferFrame };
                        controlPath = lane.Info.Path;
                        try { await old.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
                        return true;
                    }
                    catch (Exception) when (!ct.IsCancellationRequested) { }
                }
                return false;
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested || ex is SourceReadException)
        {
            if (channel is not null)
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await channel.SendAsync(handle.CancellationToken.IsCancellationRequested
                        ? MessageTypes.Cancel : MessageTypes.Pause, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception) { }
            }
            throw;
        }
        finally
        {
            workCts.Cancel();
            foreach (SslStream s in dataStreams)
            {
                try { await s.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
            }
            if (channel is not null)
            {
                try { await channel.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
            }
            // Duraklatılınca kaynak dosyalar hemen serbest kalsın (kullanıcı taşıyabilir/düzenleyebilir).
            await StopWorkersAsync().ConfigureAwait(false);
            foreach (SendLane lane in lanes) lane.Stop.Dispose();
        }
    }

    /// <summary>Bir yolun bütün veri akışlarını açar; biri açılamazsa yol kullanılmaz.</summary>
    private async Task<(SslStream[] Streams, Exception? Error)> OpenLaneAsync(DeviceInfo target, DevicePath path, int lane,
        int streams, string peerFp, AcceptMessage accept, bool hasAlternative, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (hasAlternative) limit.CancelAfter(ExtraPathTimeout);
        Task<SslStream>[] opening = Enumerable.Range(0, streams)
            .Select(_ => OpenSessionStreamAsync(target, path, ConnectionPurpose.Data, lane, peerFp, accept, limit.Token)).ToArray();
        try
        {
            return (await Task.WhenAll(opening).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            foreach (Task<SslStream> t in opening)
                if (t.IsCompletedSuccessfully) await t.Result.DisposeAsync().ConfigureAwait(false);
            return ([], ex);
        }
    }

    /// <summary>Kabul edilmiş oturuma ek bağlantı (veri akışı ya da yeni kontrol kanalı) açar.</summary>
    private async Task<SslStream> OpenSessionStreamAsync(DeviceInfo target, DevicePath path, string purpose, int lane,
        string peerFp, AcceptMessage accept, CancellationToken ct)
    {
        (SslStream stream, string dataPeerFp, _) = await ConnectAsync(target, path, ct).ConfigureAwait(false);
        try
        {
            if (!string.Equals(dataPeerFp, peerFp, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Veri bağlantısında sertifika değişti.");

            var dataChannel = new JsonChannel(stream);
            await dataChannel.SendAsync(MessageTypes.Hello, new HelloMessage(
                ProtocolConstants.ProtocolVersion, purpose, _deviceId, _deviceName(),
                accept.SessionId, accept.DataToken, MultiPath: true, Lane: lane), ct).ConfigureAwait(false);
            ReceivedMessage dataAck = await ReceiveOrThrowAsync(dataChannel, ct)
                .WaitAsync(PeerSilenceTimeout, ct).ConfigureAwait(false);
            if (dataAck.Type != MessageTypes.HelloAck)
                throw new InvalidDataException("Veri bağlantısı reddedildi.");
            return stream;
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Karşı cihazın özel avatar fotoğrafını çeker (yoksa/preset ise null).</summary>
    public async Task<byte[]?> FetchAvatarAsync(DeviceInfo target, CancellationToken ct)
    {
        (SslStream stream, _, _) = await ConnectAnyAsync(target, [], ct).ConfigureAwait(false);
        await using var channel = new JsonChannel(stream);

        await channel.SendAsync(MessageTypes.Hello, new HelloMessage(
            ProtocolConstants.ProtocolVersion, ConnectionPurpose.Avatar, _deviceId, _deviceName()), ct)
            .ConfigureAwait(false);

        ReceivedMessage? msg = await channel.ReceiveAsync(ct).ConfigureAwait(false);
        if (msg is null || msg.Type != MessageTypes.Avatar)
            return null;

        AvatarMessage avatar = msg.As<AvatarMessage>();
        if (avatar.PngBase64 is null)
            return null;

        byte[] png = Convert.FromBase64String(avatar.PngBase64);
        return png.Length <= AvatarTags.MaxImageBytes ? png : null;
    }

    /// <summary>
    /// Yolları en iyisinden başlayarak dener; yanıt vermeyen yol beklenirken sıradaki de başlar.
    /// Keşif paketleri güvenilmez olduğundan beklenen sertifikayı göstermeyen yol elenir.
    /// </summary>
    /// <param name="deadPaths">Bağlanılamayan yollar buraya eklenir.</param>
    private async Task<Connection> ConnectAnyAsync(DeviceInfo target, List<DevicePath> deadPaths, CancellationToken ct)
    {
        if (target.Paths.Count == 0)
            return await ConnectAsync(target, null, ct).ConfigureAwait(false);

        string expected = _trust.FindByDeviceId(target.DeviceId)?.CertFingerprint ?? target.CertFingerprint;
        using var race = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = new Dictionary<Task<Connection>, DevicePath>();
        var waiting = new Queue<DevicePath>(target.Paths);
        Exception? firstError = null;
        Connection? stranger = null;
        try
        {
            while (waiting.Count + running.Count > 0)
            {
                if (waiting.TryDequeue(out DevicePath? path))
                    running.Add(ConnectAsync(target, path, race.Token), path);

                Task<Task<Connection>> any = Task.WhenAny(running.Keys);
                if (waiting.Count > 0 && await Task.WhenAny(any, Task.Delay(PathStagger, race.Token)).ConfigureAwait(false) != any)
                {
                    ct.ThrowIfCancellationRequested();
                    continue;
                }

                Task<Connection> done = await any.ConfigureAwait(false);
                running.Remove(done, out DevicePath? used);
                try
                {
                    Connection connection = await done.ConfigureAwait(false);
                    if (string.Equals(connection.PeerFingerprint, expected, StringComparison.OrdinalIgnoreCase))
                        return connection;
                    deadPaths.Add(used!);
                    if (stranger is null) stranger = connection;
                    else await connection.Stream.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    deadPaths.Add(used!);
                    firstError ??= ex;
                }
            }

            if (firstError is not null) ExceptionDispatchInfo.Throw(firstError);
            Connection result = stranger!; // bütün yollarda başka kimlik: çağıran nedenini söyler
            stranger = null;
            return result;
        }
        finally
        {
            race.Cancel();
            stranger?.Stream.Dispose();
            foreach (Task<Connection> late in running.Keys)
                _ = late.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Stream.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
        }
    }

    /// <param name="path">null: keşifte arayüzü belirlenemeyen cihaz; adresine işletim sisteminin seçtiği yoldan gidilir.</param>
    private async Task<Connection> ConnectAsync(DeviceInfo target, DevicePath? path, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        // Uyuyan/kapalı cihaza bağlanma işletim sisteminin dakikalara varan varsayılanını beklemesin.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            TlsHelper.TuneSocket(socket);
            if (path is not null) PathSocket.Bind(socket, path.Local);
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Parse(path?.RemoteAddress ?? target.Address), target.Port), timeout.Token)
                .ConfigureAwait(false);
            path ??= _links.Describe(socket);
            (SslStream stream, string fingerprint) =
                await TlsHelper.AuthenticateAsClientAsync(socket, _certificate, timeout.Token).ConfigureAwait(false);
            return new Connection(stream, fingerprint, path);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            socket.Dispose();
            throw new TimeoutException("Karşı cihaza bağlanılamadı (zaman aşımı).");
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private async Task RunSenderPairingAsync(JsonChannel channel, string peerFp, HelloAckMessage peer,
        ISendInteraction interaction, CancellationToken ct)
    {
        // Deneme sayısını bu uç da kendisi sayar: sahte bir alıcı sınırsız PIN isteyip her seferinde bir tahmin sınayamasın.
        for (int attemptsLeft = PairingExchange.MaxAttempts; attemptsLeft > 0; attemptsLeft--)
        {
            PairingRound1 start = (await ReceiveAsync(MessageTypes.PairingStart).ConfigureAwait(false)).As<PairingRound1>();

            // WaitAsync: iptal, kullanıcı PIN penceresini kapatana kadar beklemesin.
            string? pin = await interaction.RequestPinAsync(peer.DeviceName, attemptsLeft, ct)
                .WaitAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(pin))
                throw new OperationCanceledException("Eşleştirme kullanıcı tarafından iptal edildi.");

            var exchange = new PairingExchange(isSender: true, pin, _ownFingerprint, peerFp);
            PairingRound1 round1 = exchange.CreateRound1();
            exchange.AcceptRound1(start);
            await channel.SendAsync(MessageTypes.PairingAnswer,
                new PairingAnswerMessage(round1, exchange.CreateRound2()), ct).ConfigureAwait(false);

            exchange.AcceptRound2((await ReceiveAsync(MessageTypes.PairingReply).ConfigureAwait(false)).As<PairingValue>());
            await channel.SendAsync(MessageTypes.PairingConfirm,
                new PairingConfirmMessage(exchange.Confirmation), ct).ConfigureAwait(false);

            ReceivedMessage result = await ReceiveAsync(MessageTypes.PairingOk, MessageTypes.PairingFail).ConfigureAwait(false);
            if (result.Type == MessageTypes.PairingFail)
                continue;
            if (!exchange.VerifyConfirmation(result.As<PairingConfirmMessage>().Tag))
                throw new InvalidOperationException(
                    "Karşı taraf doğrulanamadı (araya girme girişimi olabilir). Transfer durduruldu.");

            _trust.AddOrUpdate(peer.DeviceId, peer.DeviceName, peerFp);
            return;
        }
        throw new InvalidOperationException("PIN 3 kez yanlış girildi. Eşleştirme reddedildi.");

        async Task<ReceivedMessage> ReceiveAsync(params string[] expected)
        {
            ReceivedMessage msg = await ReceiveOrThrowAsync(channel, ct).ConfigureAwait(false);
            if (msg.Type == MessageTypes.Error)
                throw new InvalidOperationException(msg.As<ErrorMessage>().Message);
            return expected.Contains(msg.Type)
                ? msg
                : throw new InvalidDataException($"Eşleştirme sırasında beklenmeyen mesaj: {msg.Type}");
        }
    }

    private static async Task RunDataWorkerAsync(SslStream stream, ScannedTree tree, LaneScheduler scheduler,
        LaneScheduler.Worker worker, int maxChunk, CancellationToken ct)
    {
        byte[] buffer = []; // ilk parçada, bu transferin en büyük parçası kadar ayrılır
        SafeFileHandle? currentHandle = null;
        int currentFileId = -1;

        try
        {
            while (true)
            {
                SendWork work = await scheduler.NextAsync(worker, ct).ConfigureAwait(false);
                if (work.Chunk is { } chunk)
                    await SendOneAsync(chunk.FileId, chunk.Offset, chunk.Length).ConfigureAwait(false);
                foreach (ChunkRef r in work.Resend ?? [])
                    await SendOneAsync(r.FileId, r.Offset, r.Length).ConfigureAwait(false);
                for (int i = 0; i < work.EndMarkers; i++)
                {
                    await DataFraming.SendEndOfStreamAsync(stream, ct).ConfigureAwait(false);
                    worker.Lane.OnWritten(DataFraming.HeaderSize);
                }
            }
        }
        finally
        {
            currentHandle?.Dispose();
        }

        async Task SendOneAsync(int fileId, long offset, int length)
        {
            if (length is <= 0 or > ProtocolConstants.ChunkSize) // yeniden gönderim isteği karşı taraftan gelir
                throw new InvalidDataException($"Geçersiz parça isteği (fileId={fileId}, len={length}).");
            FileEntry entry = tree.Files[fileId]; // Scan kimlikleri liste sırasıyla verir
            if (fileId != currentFileId)
            {
                currentHandle?.Dispose();
                currentHandle = await OpenSourceAsync(entry, tree.LocalPathsByFileId[fileId], ct).ConfigureAwait(false);
                currentFileId = fileId;
                // Onay beklerken ya da kuyrukta büyüyen dosya eski boyutuyla kesilip "tamamlandı" sayılmasın.
                EnsureUnchanged(entry, tree.LocalPathsByFileId[fileId]);
            }

            int frameLength = DataFraming.HeaderSize + length;
            if (buffer.Length < frameLength)
                buffer = new byte[Math.Max(frameLength, DataFraming.HeaderSize + maxChunk)];

            int total = DataFraming.HeaderSize;
            while (total < frameLength)
            {
                int read;
                try
                {
                    read = RandomAccess.Read(currentHandle!, buffer.AsSpan(total, frameLength - total),
                        offset + total - DataFraming.HeaderSize);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new SourceReadException(entry.RelativePath, ex);
                }
                if (read == 0)
                    throw new InvalidDataException($"Dosya beklenenden kısa (transfer sırasında değişmiş olabilir): " +
                        $"{tree.LocalPathsByFileId[fileId]}");
                total += read;
            }

            await DataFraming.SendChunkAsync(stream, fileId, offset, buffer.AsMemory(0, frameLength), ct,
                worker.OnWritten).ConfigureAwait(false);
        }
    }

    /// <summary>Kaynağı açar. Antivirüs/yedekleme dosyayı kısa süre kilitleyebilir: vazgeçmeden önce birkaç kez dener.</summary>
    private static async Task<SafeFileHandle> OpenSourceAsync(FileEntry entry, string path, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.SequentialScan);
            }
            catch (IOException ex) when (attempt < 8 && ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new SourceReadException(entry.RelativePath, ex);
            }
        }
    }

    private static async Task<ReceivedMessage> ReceiveOrThrowAsync(JsonChannel channel, CancellationToken ct)
    {
        ReceivedMessage? msg = await channel.ReceiveAsync(ct).ConfigureAwait(false);
        return msg ?? throw new IOException("Bağlantı karşı tarafça kapatıldı.");
    }
}
