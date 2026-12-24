using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using LanBeam.Core.Models;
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

    public TransferSender(X509Certificate2 certificate, string ownFingerprint,
        TrustedDeviceStore trust, string deviceId, Func<string> deviceName)
    {
        _certificate = certificate;
        _ownFingerprint = ownFingerprint;
        _trust = trust;
        _deviceId = deviceId;
        _deviceName = deviceName;
    }

    private const int MaxReconnectAttempts = 6;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Alıcı 500 ms'de bir ilerleme yollar; bu kadar sessizlik uyuyan/kopan karşı taraf demektir.</summary>
    private static readonly TimeSpan PeerSilenceTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Veri akışı koptuğunda alıcının nedeni (iptal, disk dolu, bitti) bildirmesi için beklenen süre.</summary>
    private static readonly TimeSpan ReasonGrace = TimeSpan.FromSeconds(3);

    /// <summary>Kaynak dosya okunamadı (kilitli, izin yok, disk çıkarıldı): ağ sorunu değil, yeniden bağlanmak çözmez.</summary>
    private sealed class SourceReadException(string relativePath, Exception inner)
        : Exception($"Dosya okunamadı ({relativePath}): {inner.Message}", inner);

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

            (SslStream control, string peerFp) = await ConnectAsync(target.Address, target.Port, ct)
                .ConfigureAwait(false);
            channel = new JsonChannel(control);

            await channel.SendAsync(MessageTypes.Hello, new HelloMessage(
                ProtocolConstants.ProtocolVersion, ConnectionPurpose.Control, _deviceId, _deviceName()), ct)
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

            if (!theyTrustUs)
            {
                // Alıcı challenge gönderecek.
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

            var queue = new ConcurrentQueue<ChunkWork>(chunks);
            var resendChannel = Channel.CreateUnbounded<List<ChunkRef>>();

            // Paralel veri akışları. Hepsi bağlanmadan veri yollama: küçük dosyada alıcı ilk akışla
            // transferi bitirip oturumu siler, geride kalan bağlantılar reddedilir.
            var firstFault = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<SslStream>[] opening = Enumerable.Range(0, streamCount)
                .Select(_ => OpenDataStreamAsync(target, peerFp, accept, ct)).ToArray();
            try { await Task.WhenAll(opening).ConfigureAwait(false); }
            catch (IOException ex) { firstFault.TrySetResult(ex); }
            finally { dataStreams.AddRange(opening.Where(t => t.IsCompletedSuccessfully).Select(t => t.Result)); }

            int maxChunk = chunks.Count > 0 ? chunks.Max(c => c.Length) : 0;
            for (int i = 0; i < streamCount && dataStreams.Count == streamCount; i++)
            {
                SslStream dataStream = dataStreams[i];
                ChannelReader<List<ChunkRef>>? resends = i == 0 ? resendChannel.Reader : null; // yeniden gönderimi ilk akış üstlenir
                workers.Add(Task.Run(async () =>
                {
                    try { await RunDataWorkerAsync(dataStream, tree, queue, maxChunk, resends, workCts.Token).ConfigureAwait(false); }
                    catch (Exception ex) { firstFault.TrySetResult(ex); }
                }));
            }

            // Kontrol döngüsü: ilerleme/yeniden gönderim/sonuç mesajları. Bir akış hata verirse
            // (ör. kaynak dosya değişti) alıcı onun bitiş işaretini sonsuza dek bekler; bu yüzden
            // akışlar da izlenir ve ilk hata transferi sonlandırır.
            Task<ReceivedMessage?> pending = channel.ReceiveAsync(ct);
            Task? reasonDeadline = null;
            while (true)
            {
                Task<ReceivedMessage?> next = pending.WaitAsync(PeerSilenceTimeout, ct);
                if (reasonDeadline is null)
                    await Task.WhenAny(next, firstFault.Task).ConfigureAwait(false);
                if (firstFault.Task.IsCompleted)
                {
                    Exception fault = await firstFault.Task.ConfigureAwait(false);
                    // Ağ hatasında asıl neden (alıcı iptal etti, diski doldu, transfer bitti) kontrol
                    // kanalından gelir: kopma sayıp yeniden bağlanmadan önce kısa süre onu bekle.
                    reasonDeadline ??= Task.Delay(fault is IOException ? ReasonGrace : TimeSpan.Zero, ct);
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
                catch (TimeoutException)
                {
                    throw new TimeoutException("Alıcı yanıt vermiyor (uyku ya da ağ kopması).");
                }
                pending = channel.ReceiveAsync(ct);

                switch (msg.Type)
                {
                    case MessageTypes.Progress:
                        handle.SetBytes(msg.As<ProgressMessage>().BytesReceived);
                        handle.NotifyProgress();
                        break;

                    case MessageTypes.Resend:
                        await resendChannel.Writer.WriteAsync(msg.As<ResendMessage>().Chunks, ct)
                            .ConfigureAwait(false);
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
        }
    }

    private async Task<SslStream> OpenDataStreamAsync(DeviceInfo target, string peerFp, AcceptMessage accept,
        CancellationToken ct)
    {
        (SslStream stream, string dataPeerFp) = await ConnectAsync(target.Address, target.Port, ct).ConfigureAwait(false);
        try
        {
            if (!string.Equals(dataPeerFp, peerFp, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Veri bağlantısında sertifika değişti.");

            var dataChannel = new JsonChannel(stream);
            await dataChannel.SendAsync(MessageTypes.Hello, new HelloMessage(
                ProtocolConstants.ProtocolVersion, ConnectionPurpose.Data, _deviceId, _deviceName(),
                accept.SessionId, accept.DataToken), ct).ConfigureAwait(false);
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
        (SslStream stream, _) = await ConnectAsync(target.Address, target.Port, ct).ConfigureAwait(false);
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

    private async Task<(SslStream, string)> ConnectAsync(string address, int port, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        // Uyuyan/kapalı cihaza bağlanma işletim sisteminin dakikalara varan varsayılanını beklemesin.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            TlsHelper.TuneSocket(socket);
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Parse(address), port), timeout.Token)
                .ConfigureAwait(false);
            return await TlsHelper.AuthenticateAsClientAsync(socket, _certificate, timeout.Token).ConfigureAwait(false);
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
        string? pin = null;
        byte[]? lastSenderNonce = null;
        byte[]? lastReceiverNonce = null;

        while (true)
        {
            ReceivedMessage msg = await ReceiveOrThrowAsync(channel, ct).ConfigureAwait(false);

            switch (msg.Type)
            {
                case MessageTypes.PairingChallenge:
                {
                    PairingChallengeMessage challenge = msg.As<PairingChallengeMessage>();
                    // WaitAsync: iptal, kullanıcı PIN penceresini kapatana kadar beklemesin.
                    pin = await interaction.RequestPinAsync(peer.DeviceName, challenge.AttemptsLeft, ct)
                        .WaitAsync(ct).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(pin))
                        throw new OperationCanceledException("Eşleştirme kullanıcı tarafından iptal edildi.");

                    lastReceiverNonce = Convert.FromBase64String(challenge.VerifierNonceBase64);
                    lastSenderNonce = PairingMath.GenerateNonce();
                    byte[] proof = PairingMath.ComputeProof(pin, _ownFingerprint, peerFp,
                        lastSenderNonce, lastReceiverNonce);

                    await channel.SendAsync(MessageTypes.PairingProof, new PairingProofMessage(
                        Convert.ToBase64String(lastSenderNonce), Convert.ToBase64String(proof)), ct)
                        .ConfigureAwait(false);
                    break;
                }

                case MessageTypes.PairingOk:
                {
                    if (pin is null || lastSenderNonce is null || lastReceiverNonce is null)
                        throw new InvalidDataException("Beklenmeyen eşleştirme onayı.");

                    byte[] theirProof = Convert.FromBase64String(msg.As<PairingOkMessage>().ProofBase64);
                    byte[] expected = PairingMath.ComputeProof(pin, peerFp, _ownFingerprint,
                        lastReceiverNonce, lastSenderNonce);
                    if (!PairingMath.VerifyProof(expected, theirProof))
                        throw new InvalidOperationException(
                            "Karşı taraf doğrulanamadı (araya girme girişimi olabilir). Transfer durduruldu.");

                    _trust.AddOrUpdate(peer.DeviceId, peer.DeviceName, peerFp);
                    return;
                }

                case MessageTypes.PairingFail:
                {
                    PairingFailMessage fail = msg.As<PairingFailMessage>();
                    if (fail.AttemptsLeft <= 0)
                        throw new InvalidOperationException("PIN 3 kez yanlış girildi. Eşleştirme reddedildi.");
                    break; // yeni challenge gelecek
                }

                default:
                    throw new InvalidDataException($"Eşleştirme sırasında beklenmeyen mesaj: {msg.Type}");
            }
        }
    }

    private static async Task RunDataWorkerAsync(SslStream stream, ScannedTree tree,
        ConcurrentQueue<ChunkWork> queue, int maxChunk, ChannelReader<List<ChunkRef>>? resendReader, CancellationToken ct)
    {
        byte[] buffer = []; // ilk parçada, bu transferin en büyük parçası kadar ayrılır
        SafeFileHandle? currentHandle = null;
        int currentFileId = -1;

        try
        {
            while (queue.TryDequeue(out ChunkWork chunk))
                await SendOneAsync(chunk.FileId, chunk.Offset, chunk.Length).ConfigureAwait(false);

            await DataFraming.SendEndOfStreamAsync(stream, ct).ConfigureAwait(false);

            // Yeniden gönderim dalgaları (yalnızca ilk akış üstlenir)
            if (resendReader is not null)
            {
                while (await resendReader.WaitToReadAsync(ct).ConfigureAwait(false))
                {
                    while (resendReader.TryRead(out List<ChunkRef>? refs))
                    {
                        foreach (ChunkRef r in refs)
                            await SendOneAsync(r.FileId, r.Offset, r.Length).ConfigureAwait(false);
                    }
                    await DataFraming.SendEndOfStreamAsync(stream, ct).ConfigureAwait(false);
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

            await DataFraming.SendChunkAsync(stream, fileId, offset, buffer.AsMemory(0, frameLength), ct)
                .ConfigureAwait(false);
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
