using LanBeam.Core.Protocol;

namespace LanBeam.Core.Transfer;

/// <summary>
/// Alım oturumunun güncel kontrol bağlantısı. Taşıdığı yol koparsa gönderen öbür yoldan yenisini
/// bağlar; oturum onunla sürer.
/// </summary>
internal sealed class SessionControl(JsonChannel first)
{
    private sealed class Link(JsonChannel channel)
    {
        public JsonChannel Channel { get; } = channel;
        /// <summary>Bağlantı koptu ya da yenisi geldi.</summary>
        public TaskCompletionSource Lost { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Yerine yenisi geldi ya da oturum bitti.</summary>
        public TaskCompletionSource Replaced { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private volatile Link _link = new(first);

    public JsonChannel Current => _link.Channel;

    /// <summary>Kanal hâlâ günceldeyse koptuğunda ya da değiştirildiğinde tamamlanır.</summary>
    public Task LostOrReplaced(JsonChannel channel) =>
        _link is var link && link.Channel == channel ? link.Lost.Task : Task.CompletedTask;

    public void MarkLost(JsonChannel channel)
    {
        if (_link is var link && link.Channel == channel) link.Lost.TrySetResult();
    }

    /// <returns>Yeni kanalın yerini de bir başkası alınca ya da oturum bitince tamamlanır.</returns>
    public Task Replace(JsonChannel channel)
    {
        var next = new Link(channel);
        Link previous = Interlocked.Exchange(ref _link, next);
        previous.Lost.TrySetResult();
        previous.Replaced.TrySetResult();
        return next.Replaced.Task;
    }

    /// <summary>Kopan kanalın yerine geleni bekler; süre dolarsa null.</summary>
    public async Task<JsonChannel?> WaitForReplacementAsync(JsonChannel lost, TimeSpan timeout, CancellationToken ct)
    {
        Link link = _link;
        if (link.Channel != lost) return link.Channel;
        try { await link.Replaced.Task.WaitAsync(timeout, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException) { return null; }
        return _link.Channel != lost ? _link.Channel : null;
    }

    public void Close()
    {
        _link.Lost.TrySetResult();
        _link.Replaced.TrySetResult();
    }
}
