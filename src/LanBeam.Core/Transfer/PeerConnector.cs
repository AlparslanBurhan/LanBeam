using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography.X509Certificates;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Protocol;
using LanBeam.Core.Security;

namespace LanBeam.Core.Transfer;

internal sealed record PeerConnection(SslStream Stream, string PeerFingerprint, DevicePath Path);

/// <summary>Karşı cihaza bağlantı kurar: yol seçimi, soket ve TLS.</summary>
internal sealed class PeerConnector(X509Certificate2 certificate, TrustedDeviceStore trust, string deviceId,
    Func<string> deviceName, LinkMonitor links, TransferTimings timings)
{
    /// <summary>
    /// Yolları en iyisinden başlayarak dener; yanıt vermeyen yol beklenirken sıradaki de başlar.
    /// Keşif paketleri güvenilmez olduğundan beklenen sertifikayı göstermeyen yol elenir.
    /// </summary>
    /// <param name="deadPaths">Bağlanılamayan yollar buraya eklenir.</param>
    public async Task<PeerConnection> ConnectAnyAsync(DeviceInfo target, List<DevicePath> deadPaths, CancellationToken ct)
    {
        if (target.Paths.Count == 0)
            return await ConnectAsync(target, null, ct).ConfigureAwait(false);

        string expected = trust.FindByDeviceId(target.DeviceId)?.CertFingerprint ?? target.CertFingerprint;
        using var race = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = new Dictionary<Task<PeerConnection>, DevicePath>();
        var waiting = new Queue<DevicePath>(target.Paths);
        Exception? firstError = null;
        PeerConnection? stranger = null;
        try
        {
            while (waiting.Count + running.Count > 0)
            {
                if (waiting.TryDequeue(out DevicePath? path))
                    running.Add(ConnectAsync(target, path, race.Token), path);

                Task<Task<PeerConnection>> any = Task.WhenAny(running.Keys);
                if (waiting.Count > 0 && await Task.WhenAny(any, Task.Delay(timings.PathStagger, race.Token)).ConfigureAwait(false) != any)
                {
                    ct.ThrowIfCancellationRequested();
                    continue;
                }

                Task<PeerConnection> done = await any.ConfigureAwait(false);
                running.Remove(done, out DevicePath? used);
                try
                {
                    PeerConnection connection = await done.ConfigureAwait(false);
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
            PeerConnection result = stranger!; // bütün yollarda başka kimlik: çağıran nedenini söyler
            stranger = null;
            return result;
        }
        finally
        {
            race.Cancel();
            stranger?.Stream.Dispose();
            foreach (Task<PeerConnection> late in running.Keys)
                _ = late.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Stream.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
        }
    }

    /// <summary>Bu yoldan aynı cihaza gerçekten bağlanılabiliyor mu? Keşifte görünen yolu güvenlik duvarı kapatıyor olabilir.</summary>
    public async Task<bool> CanReachAsync(DeviceInfo target, DevicePath path, string peerFingerprint, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timings.ExtraPath);
        try
        {
            PeerConnection connection = await ConnectAsync(target, path, limit.Token).ConfigureAwait(false);
            await using SslStream stream = connection.Stream;
            return string.Equals(connection.PeerFingerprint, peerFingerprint, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Kabul edilmiş oturuma ek bağlantı (veri akışı ya da yeni kontrol kanalı) açar.</summary>
    public async Task<SslStream> JoinSessionAsync(DeviceInfo target, DevicePath path, string purpose, int lane,
        string peerFingerprint, AcceptMessage accept, CancellationToken ct)
    {
        PeerConnection connection = await ConnectAsync(target, path, ct).ConfigureAwait(false);
        try
        {
            if (!string.Equals(connection.PeerFingerprint, peerFingerprint, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException().Because(TransferFailureCode.PeerUnverified);

            var channel = new JsonChannel(connection.Stream);
            await channel.SendAsync(MessageTypes.Hello, new HelloMessage(
                ProtocolConstants.ProtocolVersion, purpose, deviceId, deviceName(),
                accept.SessionId, accept.DataToken, MultiPath: true, Lane: lane), ct).ConfigureAwait(false);
            ReceivedMessage ack = await ReceiveOrThrowAsync(channel, ct)
                .WaitAsync(timings.PeerSilence, ct).ConfigureAwait(false);
            if (ack.Type != MessageTypes.HelloAck)
                throw new InvalidDataException().Because(TransferFailureCode.UnexpectedMessage, ack.Type);
            return connection.Stream;
        }
        catch
        {
            await connection.Stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public static async Task<ReceivedMessage> ReceiveOrThrowAsync(JsonChannel channel, CancellationToken ct) =>
        await channel.ReceiveAsync(ct).ConfigureAwait(false)
        ?? throw new IOException().Because(TransferFailureCode.ConnectionLost);

    /// <param name="path">null: keşifte arayüzü belirlenemeyen cihaz; adresine işletim sisteminin seçtiği yoldan gidilir.</param>
    private async Task<PeerConnection> ConnectAsync(DeviceInfo target, DevicePath? path, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        // Uyuyan/kapalı cihaza bağlanma işletim sisteminin dakikalara varan varsayılanını beklemesin.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timings.Connect);
        try
        {
            TlsHelper.TuneSocket(socket);
            if (path is not null) PathSocket.Bind(socket, path.Local);
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Parse(path?.RemoteAddress ?? target.Address), target.Port), timeout.Token)
                .ConfigureAwait(false);
            path ??= links.Describe(socket);
            (SslStream stream, string fingerprint) =
                await TlsHelper.AuthenticateAsClientAsync(socket, certificate, timeout.Token).ConfigureAwait(false);
            return new PeerConnection(stream, fingerprint, path);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            socket.Dispose();
            throw new TimeoutException().Because(TransferFailureCode.ConnectFailed);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
