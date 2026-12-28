using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Protocol;
using LanBeam.Core.Security;

namespace LanBeam.Core.Transfer;

/// <summary>Gönderen tarafın akışı: bağlan → (gerekirse eşleş) → teklif → <see cref="SendSession"/>.</summary>
public sealed class TransferSender
{
    private const int MaxReconnectAttempts = 6;

    private readonly string _ownFingerprint;
    private readonly TrustedDeviceStore _trust;
    private readonly string _deviceId;
    private readonly Func<string> _deviceName;
    private readonly Func<PathMode> _pathMode;
    private readonly LinkMonitor _links;
    private readonly TransferTimings _timings;
    private readonly PeerConnector _connector;

    internal TransferSender(X509Certificate2 certificate, string ownFingerprint, TrustedDeviceStore trust,
        string deviceId, Func<string> deviceName, Func<PathMode> pathMode, LinkMonitor links, TransferTimings timings)
    {
        _ownFingerprint = ownFingerprint;
        _trust = trust;
        _deviceId = deviceId;
        _deviceName = deviceName;
        _pathMode = pathMode;
        _links = links;
        _timings = timings;
        _connector = new PeerConnector(certificate, trust, deviceId, deviceName, links, timings);
    }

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
                    SourceReader.EnsureUnchanged(tree);
                await AttemptAsync(target(), tree, interaction, handle, attempt, () => everAccepted = true)
                    .ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (handle.CancellationToken.IsCancellationRequested)
            {
                handle.SetState(TransferState.Cancelled, new(TransferFailureCode.Cancelled));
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
                        await handle.PauseUntilResumedAsync(TransferFailure.From(ex)).ConfigureAwait(false);
                    else
                    {
                        handle.SetState(TransferState.Reconnecting, TransferFailure.From(ex));
                        await Task.Delay(_timings.ReconnectUnit * Math.Min(30, 1 << failures), handle.CancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }
                    failures = 0;
                }
                catch (OperationCanceledException)
                {
                    handle.SetState(TransferState.Cancelled, new(TransferFailureCode.Cancelled));
                    return;
                }
            }
            catch (Exception ex)
            {
                handle.SetState(TransferState.Failed, TransferFailure.From(ex));
                return;
            }
        }
    }

    private static bool IsTransient(Exception ex) =>
        ex is IOException or SocketException or TimeoutException or AuthenticationException;

    private async Task AttemptAsync(DeviceInfo target, ScannedTree tree, ISendInteraction interaction,
        TransferHandle handle, CancellationToken ct, Action onAccepted)
    {
        SenderControl? control = null;
        SendSession? session = null;
        try
        {
            handle.SetState(TransferState.Connecting);
            var deadPaths = new List<DevicePath>();
            PeerConnection connection = await _connector.ConnectAnyAsync(target, deadPaths, ct).ConfigureAwait(false);
            var channel = new JsonChannel(connection.Stream);
            control = new SenderControl(channel, connection.Path);

            HelloAckMessage peer = await GreetAsync(channel, target, connection.PeerFingerprint, interaction, handle, ct)
                .ConfigureAwait(false);
            if (await OfferAsync(channel, tree, handle, ct).ConfigureAwait(false) is not { } accept) return;
            onAccepted();

            session = new SendSession(_connector, _links, _timings, control, target, connection.PeerFingerprint,
                peer.MultiPath, accept, tree, handle, ct);
            await session.RunAsync(deadPaths, _pathMode()).ConfigureAwait(false);
        }
        catch (Exception ex) when (ct.IsCancellationRequested || ex is SourceReadException)
        {
            // Veri akışları kapanmadan önce: alıcı kopmayı görmeden nedeni öğrensin.
            if (control is not null)
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await control.Channel.SendAsync(handle.CancellationToken.IsCancellationRequested
                        ? MessageTypes.Cancel : MessageTypes.Pause, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception) { }
            }
            throw;
        }
        finally
        {
            if (session is not null) await session.DisposeAsync().ConfigureAwait(false);
            if (control is not null) await control.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Kimlik denetimi ve gerekiyorsa eşleştirme; dönünce karşı taraf güvenilirdir.</summary>
    private async Task<HelloAckMessage> GreetAsync(JsonChannel channel, DeviceInfo target, string peerFp,
        ISendInteraction interaction, TransferHandle handle, CancellationToken ct)
    {
        await channel.SendAsync(MessageTypes.Hello, new HelloMessage(
            ProtocolConstants.ProtocolVersion, ConnectionPurpose.Control, _deviceId, _deviceName(), MultiPath: true,
            Pairing: ProtocolConstants.PairingVersion), ct)
            .ConfigureAwait(false);
        HelloAckMessage peer = (await ReceiveAsync(channel, ct, MessageTypes.HelloAck).ConfigureAwait(false)).As<HelloAckMessage>();

        // Adres bu arada (DHCP) başka bir cihaza geçmiş olabilir; o da eşleşmişse sormadan alırdı.
        if (peer.DeviceId != target.DeviceId)
            throw new IOException().Because(TransferFailureCode.WrongDevice, target.Name, peer.DeviceName);

        // Sabitlenmiş kimlik kontrolü: bu cihazla daha önce eşleştiysek parmak izi değişemez.
        TrustedDevice? known = _trust.FindByDeviceId(peer.DeviceId);
        if (known is not null && !string.Equals(known.CertFingerprint, peerFp, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException().Because(TransferFailureCode.PeerIdentityChanged, peer.DeviceName);

        if (peer.Trusted && _trust.IsTrusted(peerFp)) return peer;
        if (peer.Pairing < ProtocolConstants.PairingVersion)
            throw new InvalidOperationException().Because(TransferFailureCode.PeerTooOld, peer.DeviceName);

        handle.SetState(TransferState.Pairing);
        // Bizi tanımayan alıcı eşleştirmeyi kendisi başlatır; tanıyandan biz isteriz.
        if (peer.Trusted) await channel.SendAsync(MessageTypes.PairingRequired, ct).ConfigureAwait(false);
        await PairAsync(channel, peerFp, peer, interaction, ct).ConfigureAwait(false);
        return peer;
    }

    /// <returns>null: alıcı reddetti.</returns>
    private static async Task<AcceptMessage?> OfferAsync(JsonChannel channel, ScannedTree tree, TransferHandle handle, CancellationToken ct)
    {
        // Yarım kalan çok dosyalı transferde Accept'teki devam listesi 2 MB'ı aşabilir; karşı
        // taraf artık güvenilir.
        channel.MaxFrameBytes = ProtocolConstants.MaxOfferFrame;

        handle.SetState(TransferState.WaitingApproval);
        await channel.SendAsync(MessageTypes.Offer, new TransferOffer(
            TransferId: handle.Id,
            DisplayName: tree.DisplayName,
            TotalBytes: tree.TotalBytes,
            FileCount: tree.Files.Count,
            Files: tree.Files,
            EmptyDirectories: tree.EmptyDirectories), ct).ConfigureAwait(false);

        ReceivedMessage decision = await ReceiveAsync(channel, ct, MessageTypes.Accept, MessageTypes.Reject).ConfigureAwait(false);
        if (decision.Type == MessageTypes.Accept) return decision.As<AcceptMessage>();
        handle.SetState(TransferState.Rejected, TransferFailure.FromPeer(decision.As<RejectMessage>().Reason));
        return null;
    }

    private async Task PairAsync(JsonChannel channel, string peerFp, HelloAckMessage peer,
        ISendInteraction interaction, CancellationToken ct)
    {
        // Deneme sayısını bu uç da kendisi sayar: sahte bir alıcı sınırsız PIN isteyip her seferinde bir tahmin sınayamasın.
        for (int attemptsLeft = PairingExchange.MaxAttempts; attemptsLeft > 0; attemptsLeft--)
        {
            PairingRound1 start = (await ReceiveAsync(channel, ct, MessageTypes.PairingStart).ConfigureAwait(false)).As<PairingRound1>();

            // WaitAsync: iptal, kullanıcı PIN penceresini kapatana kadar beklemesin.
            string? pin = await interaction.RequestPinAsync(peer.DeviceName, attemptsLeft, ct)
                .WaitAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(pin))
                throw new OperationCanceledException().Because(TransferFailureCode.PairingCancelled);

            var exchange = new PairingExchange(isSender: true, pin, _ownFingerprint, peerFp);
            PairingRound1 round1 = exchange.CreateRound1();
            exchange.AcceptRound1(start);
            await channel.SendAsync(MessageTypes.PairingAnswer,
                new PairingAnswerMessage(round1, exchange.CreateRound2()), ct).ConfigureAwait(false);

            exchange.AcceptRound2((await ReceiveAsync(channel, ct, MessageTypes.PairingReply).ConfigureAwait(false)).As<PairingValue>());
            await channel.SendAsync(MessageTypes.PairingConfirm,
                new PairingConfirmMessage(exchange.Confirmation), ct).ConfigureAwait(false);

            ReceivedMessage result = await ReceiveAsync(channel, ct, MessageTypes.PairingOk, MessageTypes.PairingFail).ConfigureAwait(false);
            if (result.Type == MessageTypes.PairingFail)
                continue;
            if (!exchange.VerifyConfirmation(result.As<PairingConfirmMessage>().Tag))
                throw new InvalidOperationException().Because(TransferFailureCode.PeerUnverified);

            _trust.AddOrUpdate(peer.DeviceId, peer.DeviceName, peerFp);
            return;
        }
        throw new InvalidOperationException().Because(TransferFailureCode.PinRejected, $"{PairingExchange.MaxAttempts}");
    }

    /// <summary>Beklenen tiplerden birini okur; karşı tarafın hata bildirimi kalıcı hatadır.</summary>
    private static async Task<ReceivedMessage> ReceiveAsync(JsonChannel channel, CancellationToken ct, params string[] expected)
    {
        ReceivedMessage msg = await PeerConnector.ReceiveOrThrowAsync(channel, ct).ConfigureAwait(false);
        if (expected.Contains(msg.Type)) return msg;
        throw msg.Type == MessageTypes.Error
            ? new InvalidOperationException().Because(TransferFailureCode.FromPeer, msg.As<ErrorMessage>().Message)
            : new InvalidDataException().Because(TransferFailureCode.UnexpectedMessage, msg.Type);
    }

    /// <summary>Karşı cihazın özel avatar fotoğrafını çeker (yoksa/preset ise null).</summary>
    public async Task<byte[]?> FetchAvatarAsync(DeviceInfo target, CancellationToken ct)
    {
        PeerConnection connection = await _connector.ConnectAnyAsync(target, [], ct).ConfigureAwait(false);
        await using var channel = new JsonChannel(connection.Stream);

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
}
