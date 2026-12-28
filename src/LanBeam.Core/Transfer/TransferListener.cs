using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using LanBeam.Core.Network;
using LanBeam.Core.Protocol;
using LanBeam.Core.Security;

namespace LanBeam.Core.Transfer;

/// <summary>
/// Gelen bağlantıları dinler: kontrol bağlantılarında eşleştirme + teklif/onay akışını yürütür,
/// veri bağlantılarını aktif oturumlara bağlar.
/// </summary>
public sealed class TransferListener : IDisposable
{
    private readonly X509Certificate2 _certificate;
    private readonly string _ownFingerprint;
    private readonly TrustedDeviceStore _trust;
    private readonly string _deviceId;
    private readonly Func<string> _deviceName;
    private readonly Func<int> _defaultStreamCount;
    private readonly string _partialsDirectory;
    private readonly LinkMonitor _links;

    /// <summary>Kendi avatarımız: (etiket, özel fotoğraf PNG'si ya da null). UI/Node tarafından atanır.</summary>
    public Func<(string Tag, byte[]? Png)>? AvatarProvider { get; set; }

    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PairingResponseTimeout = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, ReceiveSession> _sessions = new();
    private readonly ConcurrentDictionary<string, SessionControl> _controls = new();
    private readonly SemaphoreSlim _connectionSlots = new(ProtocolConstants.MaxConcurrentConnections);
    private readonly PairingThrottle _pairingThrottle = new(TimeProvider.System);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    /// <summary>Yolu kopan gönderenin oturuma öbür yoldan yeniden bağlanması için beklenen süre.</summary>
    private static readonly TimeSpan ReattachTimeout = TimeSpan.FromSeconds(12);

    public bool IsListening => _listener is not null;

    /// <summary>Dinlenen port; dinleyici başlamadıysa 0.</summary>
    public int Port => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? 0;

    /// <summary>Alıcı tarafta PIN gösterilmeli.</summary>
    public event Action<PairingPrompt>? PairingStarted;

    /// <summary>Kullanıcı onayı bekleyen gelen transfer isteği.</summary>
    public event Action<IncomingOffer>? OfferReceived;

    /// <summary>Kabul edilen transfer başladı (UI listesine eklensin).</summary>
    public event Action<TransferHandle>? TransferStarted;

    public TransferListener(X509Certificate2 certificate, string ownFingerprint,
        TrustedDeviceStore trust, string deviceId, Func<string> deviceName, Func<int> defaultStreamCount,
        string partialsDirectory, LinkMonitor links)
    {
        _links = links;
        _partialsDirectory = partialsDirectory;
        _certificate = certificate;
        _ownFingerprint = ownFingerprint;
        _trust = trust;
        _deviceId = deviceId;
        _deviceName = deviceName;
        _defaultStreamCount = defaultStreamCount;
    }

    public void Start(int port)
    {
        if (_listener is not null) return;
        var listener = new TcpListener(IPAddress.Any, port);
        listener.Start(); // port doluysa burada fırlatır; dinleyici "başlamış" görünmesin
        _listener = listener;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is { } listener)
        {
            Socket socket;
            try { socket = await listener.AcceptSocketAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { continue; }

            // Eşzamanlı bağlantı üst sınırı: doluysa fazlayı hemen kapat (bağlantı seli koruması).
            if (!_connectionSlots.Wait(0))
            {
                socket.Dispose();
                continue;
            }

            _ = Task.Run(async () =>
            {
                try { await HandleConnectionAsync(socket, ct).ConfigureAwait(false); }
                finally { _connectionSlots.Release(); }
            }, ct);
        }
    }

    private async Task HandleConnectionAsync(Socket socket, CancellationToken ct)
    {
        SslStream? ssl = null;
        string remoteIp = (socket.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
        try
        {
            TlsHelper.TuneSocket(socket);

            // El sıkışma + ilk mesaj için zaman aşımı: TLS'i tamamlayıp veri göndermeyen
            // istemcilerin (slowloris) bağlantı yuvasını süresiz tutmasını engeller.
            HelloMessage hello;
            JsonChannel channel;
            string peerFp;
            using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                handshakeCts.CancelAfter(HandshakeTimeout);
                (ssl, peerFp) = await TlsHelper.AuthenticateAsServerAsync(socket, _certificate, handshakeCts.Token)
                    .ConfigureAwait(false);

                channel = new JsonChannel(ssl);
                ReceivedMessage? helloMsg = await channel.ReceiveAsync(handshakeCts.Token).ConfigureAwait(false);
                if (helloMsg is null || helloMsg.Type != MessageTypes.Hello)
                    return;

                hello = helloMsg.As<HelloMessage>();
            }

            if (hello.ProtocolVersion != ProtocolConstants.ProtocolVersion)
            {
                await channel.SendAsync(MessageTypes.Error,
                    new ErrorMessage("Uyumsuz protokol sürümü. İki tarafta da güncel sürümü kullanın."), ct)
                    .ConfigureAwait(false);
                return;
            }

            switch (hello.Purpose)
            {
                case ConnectionPurpose.Control:
                    await HandleControlAsync(channel, hello, peerFp, remoteIp, ct).ConfigureAwait(false);
                    break;
                case ConnectionPurpose.Data:
                    await HandleDataAsync(ssl, channel, hello, peerFp, _links.Describe(socket), ct).ConfigureAwait(false);
                    break;
                case ConnectionPurpose.Reattach:
                    await HandleReattachAsync(channel, hello, peerFp, ct).ConfigureAwait(false);
                    break;
                case ConnectionPurpose.Avatar:
                    // Avatar yalnızca güvenilir (eşleşmiş) cihazlara sunulur — eşleşmemiş bir
                    // cihaz özel fotoğrafımızı çekemez (gizlilik).
                    if (_trust.IsTrusted(peerFp))
                    {
                        (string tag, byte[]? png) = AvatarProvider?.Invoke() ?? ("", null);
                        await channel.SendAsync(MessageTypes.Avatar, new AvatarMessage(
                            tag, png is null ? null : Convert.ToBase64String(png)), ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await channel.SendAsync(MessageTypes.Avatar, new AvatarMessage("", null), ct)
                            .ConfigureAwait(false);
                    }
                    break;
            }
        }
        catch (Exception)
        {
            // Tekil bağlantı hataları dinleyiciyi düşürmez.
        }
        finally
        {
            if (ssl is not null)
            {
                try { await ssl.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
            }
            else
            {
                socket.Dispose();
            }
        }
    }

    private async Task HandleControlAsync(JsonChannel channel, HelloMessage hello, string peerFp,
        string remoteIp, CancellationToken ct)
    {
        bool trusted = _trust.IsTrusted(peerFp);
        bool canPair = hello.Pairing >= ProtocolConstants.PairingVersion;
        if (!trusted && !canPair)
        {
            // HelloAck yerine: 0.4.x hata metnini yalnız bu adımda gösterir.
            await channel.SendAsync(MessageTypes.Error, new ErrorMessage(
                "Bu LanBeam sürümü güvenli eşleştirmeyi desteklemiyor. İki cihazı da LanBeam 0.5.0'a güncelleyin."), ct)
                .ConfigureAwait(false);
            return;
        }

        await channel.SendAsync(MessageTypes.HelloAck,
            new HelloAckMessage(_deviceId, _deviceName(), trusted, MultiPath: true,
                ProtocolConstants.PairingVersion), ct).ConfigureAwait(false);

        if (!trusted && !await RunReceiverPairingAsync(channel, hello, peerFp, remoteIp, ct).ConfigureAwait(false))
            return;

        // Buraya ulaşıldıysa karşı taraf güvenilir (ya baştan ya da eşleşme sonrası).
        // Yalnızca şimdi büyük Offer çerçevesine izin ver — eşleşmemiş cihaz asla büyük
        // tampon ayırtamaz.
        channel.MaxFrameBytes = ProtocolConstants.MaxOfferFrame;

        while (true)
        {
            ReceivedMessage? msg = await channel.ReceiveAsync(ct).ConfigureAwait(false);
            if (msg is null) return;

            switch (msg.Type)
            {
                case MessageTypes.PairingRequired:
                    if (!canPair)
                    {
                        // 0.4.x bu adımda hata mesajını çözmez, tanımadığı mesajın tipini ekrana yazar:
                        // "Eşleştirme sırasında beklenmeyen mesaj: ..."
                        await channel.SendAsync("iki cihazı da LanBeam 0.5.0'a güncelleyin", ct).ConfigureAwait(false);
                        return;
                    }
                    if (!await RunReceiverPairingAsync(channel, hello, peerFp, remoteIp, ct).ConfigureAwait(false))
                        return;
                    break;

                case MessageTypes.Offer:
                    await HandleOfferAsync(channel, hello, peerFp, msg.As<TransferOffer>(), ct)
                        .ConfigureAwait(false);
                    return; // teklif akışı bitince kontrol bağlantısı kapanır

                case MessageTypes.Cancel:
                    return;

                default:
                    return;
            }
        }
    }

    private async Task<bool> RunReceiverPairingAsync(JsonChannel channel, HelloMessage hello,
        string peerFp, string remoteIp, CancellationToken ct)
    {
        if (!_pairingThrottle.TryStart(remoteIp, out TimeSpan wait))
        {
            await channel.SendAsync(MessageTypes.Error, new ErrorMessage(
                $"Karşı cihaz çok sık eşleştirme isteği aldı. {Math.Ceiling(wait.TotalSeconds)} saniye sonra yeniden deneyin."), ct)
                .ConfigureAwait(false);
            return false;
        }

        bool paired = false;
        try
        {
            // Bilinen bir cihazın DeviceId'si farklı bir parmak iziyle geliyorsa kullanıcıyı uyar
            // (kimlik değişmiş olabilir — sabitleme sinyali).
            TrustedDevice? knownById = _trust.FindByDeviceId(hello.DeviceId);
            bool fingerprintChanged = knownById is not null &&
                !string.Equals(knownById.CertFingerprint, peerFp, StringComparison.OrdinalIgnoreCase);

            paired = await RunPairingLoopAsync(channel, hello, peerFp, fingerprintChanged, ct)
                .ConfigureAwait(false);
            return paired;
        }
        finally
        {
            _pairingThrottle.Finish(remoteIp, paired);
        }
    }

    private async Task<bool> RunPairingLoopAsync(JsonChannel channel, HelloMessage hello,
        string peerFp, bool fingerprintChanged, CancellationToken ct)
    {
        string pin = PairingExchange.GeneratePin();
        var prompt = new PairingPrompt
        {
            Pin = pin,
            PeerName = hello.DeviceName,
            FingerprintChanged = fingerprintChanged,
        };
        PairingStarted?.Invoke(prompt);

        // Karşı taraf makul sürede yanıt vermezse bağlantı yuvasını serbest bırak.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, prompt.CancellationToken);
        linked.CancelAfter(PairingResponseTimeout);

        try
        {
            for (int attempt = 0; attempt < PairingExchange.MaxAttempts; attempt++)
            {
                var exchange = new PairingExchange(isSender: false, pin, _ownFingerprint, peerFp);
                await channel.SendAsync(MessageTypes.PairingStart, exchange.CreateRound1(), linked.Token).ConfigureAwait(false);

                ReceivedMessage? msg = await channel.ReceiveAsync(linked.Token).ConfigureAwait(false);
                if (msg?.Type != MessageTypes.PairingAnswer) break;
                PairingAnswerMessage answer = msg.As<PairingAnswerMessage>();
                exchange.AcceptRound1(answer.Round1);
                PairingValue reply = exchange.CreateRound2();
                exchange.AcceptRound2(answer.Round2);
                await channel.SendAsync(MessageTypes.PairingReply, reply, linked.Token).ConfigureAwait(false);

                // Kendi onayımız, gönderenin onayı doğrulanmadan yollanmaz: yoksa tahmini sayılmadan sınanırdı.
                msg = await channel.ReceiveAsync(linked.Token).ConfigureAwait(false);
                if (msg?.Type != MessageTypes.PairingConfirm) break;
                if (exchange.VerifyConfirmation(msg.As<PairingConfirmMessage>().Tag))
                {
                    await channel.SendAsync(MessageTypes.PairingOk,
                        new PairingConfirmMessage(exchange.Confirmation), linked.Token).ConfigureAwait(false);

                    _trust.AddOrUpdate(hello.DeviceId, hello.DeviceName, peerFp);
                    prompt.Complete(true);
                    return true;
                }

                await channel.SendAsync(MessageTypes.PairingFail, linked.Token).ConfigureAwait(false);
            }

            prompt.Complete(false);
            return false;
        }
        catch (Exception)
        {
            prompt.Complete(false);
            throw;
        }
    }

    private async Task HandleOfferAsync(JsonChannel channel, HelloMessage hello, string peerFp,
        TransferOffer offer, CancellationToken ct)
    {
        string partialPath = PartialState.PathFor(_partialsDirectory, peerFp, PartialState.ComputeSignature(offer.Files));

        // Gönderen yeniden bağlandıysa eski oturum ölü soketi bekliyor olabilir: kapat, dosyaları bıraksın.
        // Başarıyla biten oturum dosyalarını zaten bırakmıştır; onun son sözünü beklemeye gerek yok.
        foreach (ReceiveSession old in _sessions.Values.Where(s => s.PartialPath == partialPath &&
                     s.Completion is not { IsCompletedSuccessfully: true, Result: null }).ToList())
        {
            old.Fail("Bağlantı koptu.");
            await old.Closed.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        }

        // Gönderenin vazgeçmesini de dinle (okuyucu tek olmalı; oturum bu okumadan devam eder).
        Task<ReceivedMessage?> readTask = channel.ReceiveAsync(ct);
        string? destination;

        if (PartialState.TryLoad(partialPath) is { AutoResume: true } previous &&
            Directory.Exists(previous.DestinationRoot))
        {
            // Kopan/duraklatılan bu içeriği kullanıcı bu klasöre zaten kabul etmişti: sormadan devam.
            destination = previous.DestinationRoot;
        }
        else
        {
            var incoming = new IncomingOffer
            {
                Offer = offer,
                SenderName = hello.DeviceName,
                SenderDeviceId = hello.DeviceId,
                SenderFingerprint = peerFp,
            };
            OfferReceived?.Invoke(incoming);

            Task first = await Task.WhenAny(incoming.Decision, readTask).ConfigureAwait(false);
            if (first == readTask)
            {
                // EOF ya da cancel: gönderen vazgeçti.
                incoming.MarkRevoked();
                return;
            }

            destination = await incoming.Decision.ConfigureAwait(false);
            if (destination is null)
            {
                await channel.SendAsync(MessageTypes.Reject,
                    new RejectMessage("Alıcı transferi reddetti."), ct).ConfigureAwait(false);
                return;
            }
        }

        // Kötü niyetli/hatalı teklif doğrulaması: yinelenen fileId, negatif boyut, güvensiz yol.
        if (ValidateOffer(offer, destination) is { } invalid)
        {
            await channel.SendAsync(MessageTypes.Reject, new RejectMessage(invalid), ct).ConfigureAwait(false);
            return;
        }

        var handle = new TransferHandle
        {
            Direction = TransferDirection.Receive,
            DisplayName = offer.DisplayName,
            PeerName = hello.DeviceName,
            PeerDeviceId = hello.DeviceId,
            ContentKey = partialPath,
        };

        int streamCount = Math.Clamp(_defaultStreamCount(), 1, 8);
        using var session = new ReceiveSession(offer, destination, peerFp, streamCount, handle, partialPath)
        {
            SenderIsMultiPath = hello.MultiPath,
        };
        var control = new SessionControl(channel);
        if (CheckFreeSpace(destination, session.BytesNeededOnDisk) is { } noSpace)
        {
            await channel.SendAsync(MessageTypes.Reject, new RejectMessage(noSpace), ct).ConfigureAwait(false);
            return;
        }
        if (!_sessions.TryAdd(session.SessionId, session) || !_controls.TryAdd(session.SessionId, control))
            throw new InvalidOperationException("Oturum kimliği çakışması.");

        try
        {
            session.ResendNeeded += chunks =>
            {
                _ = control.Current.SendAsync(MessageTypes.Resend, new ResendMessage(chunks), ct);
            };

            handle.SetState(TransferState.Transferring);
            TransferStarted?.Invoke(handle);
            session.SavePartial(); // ilk parçadan önce kopsa da hedef klasör ve ad eşlemesi hatırlansın

            await channel.SendAsync(MessageTypes.Accept, new AcceptMessage(
                session.SessionId, session.DataToken, streamCount,
                session.GetResumeCompletedChunks() is { Count: > 0 } resume ? resume : null), ct)
                .ConfigureAwait(false);

            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct, handle.CancellationToken);

            // İlerleme raporu + periyodik resume kaydı
            Task progressLoop = Task.Run(async () =>
            {
                int tick = 0;
                while (!session.Completion.IsCompleted && !sessionCts.Token.IsCancellationRequested)
                {
                    try { await Task.Delay(500, sessionCts.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }

                    JsonChannel current = control.Current;
                    try
                    {
                        await current.SendAsync(MessageTypes.Progress, CurrentProgress(), sessionCts.Token).ConfigureAwait(false);
                    }
                    catch (Exception) when (!sessionCts.Token.IsCancellationRequested && session.SurvivesPathLoss)
                    {
                        control.MarkLost(current); // öbür yoldan yeni kontrol bağlantısı gelebilir; kararı controlLoop verir
                    }
                    catch (Exception)
                    {
                        // Gönderen uyudu/koptu: veri okuması TCP zaman aşımını beklemesin.
                        if (!sessionCts.Token.IsCancellationRequested) session.Fail("Bağlantı koptu.");
                        break;
                    }

                    handle.NotifyProgress();
                    if (++tick % 6 == 0)
                        session.SavePartial();
                }
            });

            // Gönderenden gelen mesajları dinle (iptal/duraklatma/hata), bekleyen readTask'ten devam et.
            TransferState endState = TransferState.Failed;
            Task controlLoop = Task.Run(async () =>
            {
                Task<ReceivedMessage?> pending = readTask;
                JsonChannel source = channel;
                while (!session.Completion.IsCompleted || session.SurvivesPathLoss)
                {
                    ReceivedMessage? msg = null;
                    bool closed = false; // gönderen düzgün kapattı (yol kopması değil)
                    if (await Task.WhenAny(pending, control.LostOrReplaced(source)).ConfigureAwait(false) == pending)
                    {
                        try
                        {
                            msg = await pending.ConfigureAwait(false);
                            closed = msg is null;
                        }
                        catch (Exception) { }
                    }

                    if (msg is null)
                    {
                        bool finished = session.Completion.IsCompleted;
                        if (!session.SurvivesPathLoss || finished && closed ||
                            await control.WaitForReplacementAsync(source, ReattachTimeout, sessionCts.Token).ConfigureAwait(false) is not { } replacement)
                        {
                            session.Fail("Bağlantı koptu.");
                            return;
                        }
                        source = replacement;
                        pending = replacement.ReceiveAsync(sessionCts.Token);
                        // Eski bağlantıda kaybolmuş olabilecek son söz ya da istek yinelenir.
                        if (session.Completion is { IsCompletedSuccessfully: true, Result: null })
                            await SendLastWordAsync<object?>(replacement, MessageTypes.Complete, null).ConfigureAwait(false);
                        else
                            session.RepeatResendRequest();
                        continue;
                    }

                    switch (msg.Type)
                    {
                        case MessageTypes.Pause:
                            endState = TransferState.Paused;
                            session.Fail("Gönderen duraklattı.");
                            return;
                        case MessageTypes.Cancel:
                            endState = TransferState.Cancelled;
                            session.Fail("Gönderen transferi iptal etti.", autoResume: false);
                            return;
                        case MessageTypes.Error:
                            session.Fail(msg.As<ErrorMessage>().Message);
                            return;
                    }

                    pending = source.ReceiveAsync(sessionCts.Token);
                }
            });

            Task<string?> completionTask = session.Completion;
            Task cancelledTask = Task.Delay(Timeout.Infinite, sessionCts.Token);
            await Task.WhenAny(completionTask, cancelledTask).ConfigureAwait(false);

            if (handle.CancellationToken.IsCancellationRequested && completionTask is not { IsCompleted: true, Result: null })
            {
                session.Fail("Transfer iptal edildi.", autoResume: false);
                await SendLastWordAsync<object?>(control.Current, MessageTypes.Cancel, null).ConfigureAwait(false);
                handle.SetState(TransferState.Cancelled, "Transfer iptal edildi.");
                await WaitForSenderToCloseAsync(2000).ConfigureAwait(false);
                return;
            }

            string? failure = await completionTask.ConfigureAwait(false);
            if (failure is null)
            {
                // Dosyalar tamam: bildirim gönderene ulaşmasa da bu transfer bitti.
                handle.SetState(TransferState.Completed);
                await SendLastWordAsync(control.Current, MessageTypes.Progress, CurrentProgress()).ConfigureAwait(false);
                await SendLastWordAsync<object?>(control.Current, MessageTypes.Complete, null).ConfigureAwait(false);
                // Küçük dosyada 0.4.0 gönderen kalan veri bağlantılarını hâlâ kuruyor olabilir. Oturum
                // hemen silinirse onlar reddedilir ve gönderen "Aktarılıyor"da asılı kalır.
                // Çok yolda kontrolün yolu tam bu sırada kopmuş olabilir: gönderen öbür yoldan gelip sonucu alsın.
                await WaitForSenderToCloseAsync(session.SurvivesPathLoss ? 15_000 : 5000).ConfigureAwait(false);
                return;
            }

            // Yerel hata (ör. disk dolu) ise gönderen boşuna yeniden denemesin, nedeni görsün. Ağ
            // kopmasında hata mesajı yollama: gönderen onu kalıcı sayar, oysa yeniden bağlanabilir.
            if (session.IsLocalFailure)
            {
                await SendLastWordAsync(control.Current, MessageTypes.Error, new ErrorMessage(failure)).ConfigureAwait(false);
                handle.SetState(TransferState.Failed, failure);
                await WaitForSenderToCloseAsync(2000).ConfigureAwait(false);
                return;
            }
            // Gönderen duraklatınca/iptal edince veri akışı kontrol mesajından önce kopabilir:
            // nedeni doğru göstermek için o mesajı kısa süre bekle.
            await WaitForSenderToCloseAsync(1000).ConfigureAwait(false);
            handle.SetState(endState, failure);

            ProgressMessage CurrentProgress() =>
                new(handle.BytesTransferred, session.SenderIsMultiPath ? session.LaneBytes() : null);

            // Oturum kapanınca veri soketleri de kopar. Gönderen bunu son mesajımızdan önce görürse
            // ağ kopması sanıp yeniden bağlanır: önce o kontrol bağlantısını kapatsın.
            Task WaitForSenderToCloseAsync(int timeoutMs) => Task.WhenAny(controlLoop, Task.Delay(timeoutMs, ct));
        }
        finally
        {
            _sessions.TryRemove(session.SessionId, out _);
            _controls.TryRemove(session.SessionId, out _);
            control.Close();
            // Kabul mesajı gönderilemeden kopan bağlantı: satır "Aktarılıyor"da, uyku engeli açık kalmasın.
            if (handle.IsBusy)
            {
                session.Fail("Bağlantı koptu.");
                handle.SetState(TransferState.Failed, "Bağlantı koptu.");
            }
        }
    }

    /// <summary>Oturum kapanırken karşı tarafa son mesaj; bağlantı zaten kopmuş olabilir.</summary>
    private static async Task SendLastWordAsync<T>(JsonChannel channel, string type, T body)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await channel.SendAsync(type, body, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    /// <summary>Teklifi kabul etmeden önce doğrular. Sorun varsa reddetme nedenini, yoksa null döner.</summary>
    private static string? ValidateOffer(TransferOffer offer, string destination)
    {
        if (offer.Files.Count == 0 && offer.EmptyDirectories.Count == 0)
            return "Boş teklif.";

        if (offer.Files.Any(f => f.Size < 0))
            return "Geçersiz dosya boyutu (negatif).";

        // Onay penceresi ve disk alanı denetimi TotalBytes'a dayanır; dosyaların gerçek toplamı olmalı.
        long total = 0;
        foreach (FileEntry f in offer.Files)
        {
            if (f.Size > offer.TotalBytes - total)
                return "Teklifteki toplam boyut dosyalarla uyuşmuyor.";
            total += f.Size;
        }
        if (total != offer.TotalBytes)
            return "Teklifteki toplam boyut dosyalarla uyuşmuyor.";

        // Yinelenen fileId → alıcıda sessiz veri kaybına yol açar; reddet.
        if (offer.Files.Select(f => f.Id).Distinct().Count() != offer.Files.Count)
            return "Teklifte yinelenen dosya kimliği var.";

        // Aynı yola düşen iki dosya birbirini sessizce ezer (0.4.0, farklı klasörlerden aynı adlı
        // dosyaları böyle gönderiyor; büyük/küçük harfe duyarsız diskte "A.txt" ile "a.txt" de aynıdır).
        var paths = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        if (offer.Files.FirstOrDefault(f => !paths.Add(f.RelativePath)) is { } twin)
            return $"Teklifte aynı ada sahip birden çok dosya var, ayrı ayrı gönderin: {twin.RelativePath}";

        // Yol hatası transfer ortasında değil, baştan anlaşılır bir nedenle reddedilsin.
        try
        {
            foreach (string path in offer.Files.Select(f => f.RelativePath).Concat(offer.EmptyDirectories))
                FileTreeScanner.ResolveDestinationPath(destination, path);
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }

        return null;
    }

    /// <summary>Hedef diskte yeterli boş alan var mı? (Devasa boyut bildirip diski doldurmayı engeller.)</summary>
    private static string? CheckFreeSpace(string destination, long needed)
    {
        try
        {
            // macOS/Linux'ta kök hep "/" olduğundan harici disk yerine sistem diski ölçülürdü;
            // orada DriveInfo klasör yolunu kabul edip onun bulunduğu birimi verir.
            string full = Path.GetFullPath(destination);
            string? root = OperatingSystem.IsWindows() ? Path.GetPathRoot(full) : full;
            if (!string.IsNullOrEmpty(root))
            {
                long free = new DriveInfo(root).AvailableFreeSpace;
                // %2 pay bırak.
                if (needed > free - free / 50)
                    return $"Hedef diskte yeterli alan yok ({needed / (1024 * 1024)} MB gerekli).";
            }
        }
        catch (Exception)
        {
            // Boş alan belirlenemedi (ör. ağ yolu): engelleme, transfere izin ver.
        }
        return null;
    }

    /// <summary>Bağlantının ait olduğu oturum; oturum anahtarı ve sertifika tutmuyorsa null.</summary>
    private ReceiveSession? FindSession(HelloMessage hello, string peerFp) =>
        hello.SessionId is not null &&
        _sessions.TryGetValue(hello.SessionId, out ReceiveSession? session) &&
        string.Equals(session.DataToken, hello.DataToken, StringComparison.Ordinal) &&
        string.Equals(session.SenderFingerprint, peerFp, StringComparison.OrdinalIgnoreCase) ? session : null;

    /// <summary>Yolu kopan kontrol bağlantısının yerine geçer; oturum bitene ya da yenisi gelene kadar açık kalır.</summary>
    private async Task HandleReattachAsync(JsonChannel channel, HelloMessage hello, string peerFp, CancellationToken ct)
    {
        if (FindSession(hello, peerFp) is not { SurvivesPathLoss: true } session ||
            !_controls.TryGetValue(session.SessionId, out SessionControl? control))
            return;

        channel.MaxFrameBytes = ProtocolConstants.MaxOfferFrame;
        await channel.SendAsync(MessageTypes.HelloAck,
            new HelloAckMessage(_deviceId, _deviceName(), true, MultiPath: true), ct).ConfigureAwait(false);
        await control.Replace(channel).WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task HandleDataAsync(SslStream ssl, JsonChannel channel, HelloMessage hello,
        string peerFp, DevicePath path, CancellationToken ct)
    {
        if (FindSession(hello, peerFp) is not { } session)
            return; // geçersiz veri bağlantısı: sessizce kapat
        TransferLane lane = session.JoinLane(hello.Lane, path);

        await channel.SendAsync(MessageTypes.HelloAck,
            new HelloAckMessage(_deviceId, _deviceName(), true), ct).ConfigureAwait(false);

        try
        {
            await session.RunDataStreamAsync(ssl, ct, lane).ConfigureAwait(false);
            if (!session.Completion.IsCompleted && session.SurvivesPathLoss) lane.IsUp = false; // gönderen bu yolu bıraktı
        }
        catch (OperationCanceledException) { }
        catch (IOException) when (session.SurvivesPathLoss)
        {
            // Bu yol koptu. Gönderen kalanı öbür yoldan yollar; o da koptuysa kontrol bağlantısı bildirir.
            if (!session.Completion.IsCompleted) lane.IsUp = false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Okuma hatası = ağ koptu (gönderen yeniden bağlanabilir); geçersiz başlık = kalıcı hata.
            if (!session.Completion.IsCompleted)
                session.Fail($"Veri akışı hatası: {ex.Message}", local: ex is not IOException);
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _listener?.Stop();
        // Çıkarken süren alımlar kaydını tamamlasın; yoksa devamda bütün parçalar yeniden okunur.
        Task.WhenAll(_sessions.Values.Select(s => s.Closed)).Wait(TimeSpan.FromSeconds(3));
        _cts?.Dispose();
        _connectionSlots.Dispose();
        _cts = null;
        _listener = null;
    }
}
