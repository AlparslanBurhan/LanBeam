using LanBeam.Core.Protocol;

namespace LanBeam.Core.Transfer;

/// <summary>
/// Kabul edilmiş alımın kontrol bağlantısı: ilerlemeyi bildirir, gönderenin iptal/duraklatma mesajlarını
/// dinler, kopan yolun yenisini bekler ve sonucu iki tarafa yazar. Dosyalar <see cref="ReceiveSession"/>'dadır.
/// </summary>
internal sealed class ReceiveRun(ReceiveSession session, SessionControl control, TransferHandle handle,
    TransferTimings timings, CancellationToken ct)
{
    private static readonly TransferFailure ConnectionLost = new(TransferFailureCode.ConnectionLost);

    /// <summary>Gönderenin mesajına göre bitiş durumu; mesaj gelmediyse hata.</summary>
    private TransferState _endState = TransferState.Failed;

    private bool Succeeded => session.Completion is { IsCompletedSuccessfully: true, Result: null };

    private ProgressMessage CurrentProgress =>
        new(handle.BytesTransferred, session.SenderIsMultiPath ? session.LaneBytes() : null, handle.IsWaitingForDisk);

    /// <param name="pending">Kanalda zaten süren okuma (kanalın tek okuyucusu olmalı).</param>
    public async Task RunAsync(JsonChannel channel, Task<ReceivedMessage?> pending)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, handle.CancellationToken);
        CancellationToken stopped = stop.Token;
        _ = Task.Run(() => ReportProgressAsync(stopped));
        Task listening = Task.Run(() => ListenAsync(channel, pending, stopped));
        try
        {
            await Task.WhenAny(session.Completion, Task.Delay(Timeout.Infinite, stopped)).ConfigureAwait(false);
            if (handle.CancellationToken.IsCancellationRequested && !Succeeded)
                await CancelAsync(listening).ConfigureAwait(false);
            else if (await session.Completion.ConfigureAwait(false) is { } failure)
                await FailAsync(failure, listening).ConfigureAwait(false);
            else
                await CompleteAsync(listening).ConfigureAwait(false);
        }
        finally
        {
            stop.Cancel(); // döngüler oturumdan uzun yaşamasın
        }
    }

    private async Task CancelAsync(Task listening)
    {
        var cancelled = new TransferFailure(TransferFailureCode.Cancelled);
        session.Fail(cancelled, autoResume: false);
        await SendLastWordAsync<object?>(control.Current, MessageTypes.Cancel, null).ConfigureAwait(false);
        handle.SetState(TransferState.Cancelled, cancelled);
        await WaitForSenderToCloseAsync(listening, 2000).ConfigureAwait(false);
    }

    private async Task CompleteAsync(Task listening)
    {
        // Dosyalar tamam: bildirim gönderene ulaşmasa da bu transfer bitti.
        handle.SetState(TransferState.Completed);
        await SendLastWordAsync(control.Current, MessageTypes.Progress, CurrentProgress).ConfigureAwait(false);
        await SendLastWordAsync<object?>(control.Current, MessageTypes.Complete, null).ConfigureAwait(false);
        // Küçük dosyada 0.4.0 gönderen kalan veri bağlantılarını hâlâ kuruyor olabilir. Oturum
        // hemen silinirse onlar reddedilir ve gönderen "Aktarılıyor"da asılı kalır.
        // Çok yolda kontrolün yolu tam bu sırada kopmuş olabilir: gönderen öbür yoldan gelip sonucu alsın.
        await WaitForSenderToCloseAsync(listening, session.SurvivesPathLoss ? 15_000 : 5000).ConfigureAwait(false);
    }

    private async Task FailAsync(TransferFailure failure, Task listening)
    {
        // Yerel hata (ör. disk dolu) ise gönderen boşuna yeniden denemesin, nedeni görsün. Ağ
        // kopmasında hata mesajı yollama: gönderen onu kalıcı sayar, oysa yeniden bağlanabilir.
        if (session.IsLocalFailure)
        {
            await SendLastWordAsync(control.Current, MessageTypes.Error, failure.ToErrorMessage()).ConfigureAwait(false);
            handle.SetState(TransferState.Failed, failure);
            await WaitForSenderToCloseAsync(listening, 2000).ConfigureAwait(false);
            return;
        }
        // Gönderen duraklatınca/iptal edince veri akışı kontrol mesajından önce kopabilir:
        // nedeni doğru göstermek için o mesajı kısa süre bekle.
        await WaitForSenderToCloseAsync(listening, 1000).ConfigureAwait(false);
        handle.SetState(_endState, failure);
    }

    /// <summary>
    /// Oturum kapanınca veri soketleri de kopar. Gönderen bunu son mesajımızdan önce görürse
    /// ağ kopması sanıp yeniden bağlanır: önce o kontrol bağlantısını kapatsın.
    /// </summary>
    private Task WaitForSenderToCloseAsync(Task listening, int timeoutMs) => Task.WhenAny(listening, Task.Delay(timeoutMs, ct));

    /// <summary>İlerleme raporu ve periyodik resume kaydı.</summary>
    private async Task ReportProgressAsync(CancellationToken stopped)
    {
        Task saving = Task.CompletedTask;
        for (int tick = 1; ; tick++)
        {
            try { await Task.Delay(timings.Tick, stopped).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            if (session.Completion.IsCompleted) return;

            handle.IsWaitingForDisk = session.Writes.IsWaiting();
            JsonChannel current = control.Current;
            try
            {
                await current.SendAsync(MessageTypes.Progress, CurrentProgress, stopped).ConfigureAwait(false);
            }
            catch (Exception)
            {
                if (stopped.IsCancellationRequested) return;
                if (!session.SurvivesPathLoss)
                {
                    session.Fail(ConnectionLost); // gönderen uyudu/koptu: veri okuması TCP zaman aşımını beklemesin
                    return;
                }
                control.MarkLost(current); // öbür yoldan yeni kontrol bağlantısı gelebilir; kararı ListenAsync verir
            }

            handle.NotifyProgress();
            // Ayrı görevde: tıkanan disk kaydı bekletirken gönderen ilerleme almayı sürdürsün, yoksa bağlantıyı kopmuş sayar.
            if (tick % 6 == 0 && saving.IsCompleted) saving = Task.Run(() => session.SavePartial());
        }
    }

    /// <summary>Gönderenden gelen iptal/duraklatma/hata mesajlarını dinler; kopan bağlantının yenisini bekler.</summary>
    private async Task ListenAsync(JsonChannel source, Task<ReceivedMessage?> pending, CancellationToken stopped)
    {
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
                    await control.WaitForReplacementAsync(source, timings.Reattach, stopped).ConfigureAwait(false) is not { } replacement)
                {
                    session.Fail(ConnectionLost);
                    return;
                }
                source = replacement;
                pending = replacement.ReceiveAsync(stopped);
                // Eski bağlantıda kaybolmuş olabilecek son söz ya da istek yinelenir.
                if (Succeeded)
                    await SendLastWordAsync<object?>(replacement, MessageTypes.Complete, null).ConfigureAwait(false);
                else
                    session.RepeatResendRequest();
                continue;
            }

            switch (msg.Type)
            {
                case MessageTypes.Pause:
                    _endState = TransferState.Paused;
                    session.Fail(new(TransferFailureCode.PausedByPeer));
                    return;
                case MessageTypes.Cancel:
                    _endState = TransferState.Cancelled;
                    session.Fail(new(TransferFailureCode.CancelledByPeer), autoResume: false);
                    return;
                case MessageTypes.Error:
                    // Kodlar yalnız alıcının bildirdikleridir; gönderenden gelen hatanın metni gösterilir.
                    session.Fail(TransferFailure.FromPeer(msg.As<ErrorMessage>().Message));
                    return;
            }
            pending = source.ReceiveAsync(stopped);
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
}
