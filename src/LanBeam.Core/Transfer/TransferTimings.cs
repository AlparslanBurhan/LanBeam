namespace LanBeam.Core.Transfer;

/// <summary>Aktarımın bekleme süreleri. Birbirine bağlıdırlar; testler hepsini birlikte kısaltır.</summary>
internal sealed record TransferTimings
{
    public TimeSpan Connect { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Bir yol bu sürede bağlanamazsa sıradaki de denenmeye başlar.</summary>
    public TimeSpan PathStagger { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Başka çalışan yol varken bir yola bağlanmak için verilen süre.</summary>
    public TimeSpan ExtraPath { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Alıcının ilerleme bildirme ve gönderenin yolları denetleme aralığı.</summary>
    public TimeSpan Tick { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Bu kadar yakında ilerleyen yol (ya da haber veren alıcı) sağlam sayılır; Tick'in birkaç katı olmalı.</summary>
    public TimeSpan Alive { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Öbür yol sağlamken bu kadar süre hiçbir şey teslim etmeyen yol kopmuş sayılır (çekilen kablo RST üretmez).</summary>
    public TimeSpan PathStall { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Alıcı her Tick'te ilerleme yollar; bu kadar sessizlik uyuyan/kopan karşı taraf demektir.</summary>
    public TimeSpan PeerSilence { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Veri akışı koptuğunda alıcının nedeni (iptal, disk dolu, bitti) bildirmesi için beklenen süre.</summary>
    public TimeSpan ReasonGrace { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Yolu kopan gönderenin oturuma öbür yoldan yeniden bağlanması için beklenen süre: gönderenin kopmayı
    /// fark etmesi (PathStall) ile yolları denemesinden (yol başına ExtraPath) uzun olmalı.
    /// </summary>
    public TimeSpan Reattach { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>Daha hızlı bir yol (geri takılan kablo) aktarım ona taşınmadan önce bu kadar süre görünür kalmalı.</summary>
    public TimeSpan PathSettle { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Bundan kısa sürede bitecek aktarım yol değiştirmez: geçiş kazandırmaz.</summary>
    public TimeSpan WorthMoving { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>İlk yeniden bağlanma beklemesinin yarısı; her başarısız denemede katlanır.</summary>
    public TimeSpan ReconnectUnit { get; init; } = TimeSpan.FromSeconds(1);
}
