using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;

namespace LanBeam.Core.Transfer;

/// <summary>Aktarımın neden durduğu. Metin arayüzde yerelleştirilir; {0}, {1} yer tutucuları Args'tır.</summary>
public enum TransferFailureCode
{
    /// <summary>Bu cihazın kullanıcısı iptal etti.</summary>
    Cancelled,
    CancelledByPeer,
    /// <summary>Gönderen duraklattı (alıcıda).</summary>
    PausedByPeer,
    RejectedByPeer,

    ConnectionLost,
    /// <summary>{0} ağ arayüzü.</summary>
    PathLost,
    /// <summary>Bağlantı kurulamadı: yanıt yok, reddedildi ya da ulaşılamıyor.</summary>
    ConnectFailed,
    PeerNotResponding,
    /// <summary>Hedefin adresinde başka cihaz var. {0} hedef, {1} yanıt veren.</summary>
    WrongDevice,
    /// <summary>Karşı taraf anlaşılmayan bir mesaj yolladı. {0} mesaj tipi.</summary>
    UnexpectedMessage,
    /// <summary>Bozuk ya da kurala uymayan veri geldi. {0} teknik ayrıntı (Türkçe, kabloya da yazılır).</summary>
    ProtocolError,

    /// <summary>Eşleşmiş cihaz başka bir sertifika gösterdi. {0} cihaz.</summary>
    PeerIdentityChanged,
    /// <summary>Kimlik doğrulanamadı; araya girme girişimi olabilir.</summary>
    PeerUnverified,
    /// <summary>Güvenli eşleştirmeyi bilmeyen sürüm. {0} cihaz.</summary>
    PeerTooOld,
    PairingCancelled,
    /// <summary>PIN {0} kez yanlış girildi.</summary>
    PinRejected,

    /// <summary>{0} yol.</summary>
    SourceMissing,
    /// <summary>{0} yol, {1} işletim sisteminin nedeni.</summary>
    SourceUnreadable,
    /// <summary>Gönderilecek içerik taranamadı. {0} işletim sisteminin nedeni.</summary>
    ScanFailed,
    /// <summary>Dosya aktarım sırasında değişti. {0} yol.</summary>
    SourceChanged,
    /// <summary>Alıcı yazamadı. {0} yol, {1} işletim sisteminin nedeni.</summary>
    WriteFailed,
    /// <summary>Veriler geldi, son adım başarısız. {0} işletim sisteminin nedeni.</summary>
    FinishFailed,

    /// <summary>Karşı cihazın kendi yazdığı metin: {0}.</summary>
    FromPeer,
    /// <summary>İşletim sisteminin hata metni: {0}.</summary>
    Other,
}

public sealed record TransferFailure(TransferFailureCode Code, params string[] Args)
{
    /// <summary>Kablodaki ret metni (0.4.x ile aynı); en sık görülen neden olduğu için koda çevrilir.</summary>
    internal const string RejectedText = "Alıcı transferi reddetti.";

    internal static TransferFailure FromPeer(string text) =>
        text == RejectedText ? new(TransferFailureCode.RejectedByPeer) : new(TransferFailureCode.FromPeer, text);

    internal static TransferFailure From(Exception ex) =>
        ex.Data[typeof(TransferFailure)] as TransferFailure ?? ex switch
        {
            EndOfStreamException or IOException { InnerException: SocketException } => new(TransferFailureCode.ConnectionLost),
            SocketException or AuthenticationException => new(TransferFailureCode.ConnectFailed),
            TimeoutException => new(TransferFailureCode.PeerNotResponding),
            InvalidDataException or JsonException => new(TransferFailureCode.ProtocolError, ex.Message),
            _ => new(TransferFailureCode.Other, ex.Message),
        };

    /// <summary>Alıcının kendi hatasını gönderene bildirdiği metin. Protokol kod taşımaz.</summary>
    internal string WireText => Code switch
    {
        TransferFailureCode.WriteFailed => $"Dosya yazılamadı ({Args[0]}): {Args[1]}",
        TransferFailureCode.FinishFailed => $"Tamamlama hatası: {Args[0]}",
        _ => $"Veri akışı hatası: {string.Join(' ', Args)}",
    };

    public override string ToString() => $"{Code}({string.Join(", ", Args)})";
}

internal static class TransferFailureExtensions
{
    /// <summary>Nedeni hataya iliştirir. Hatanın türü ayrıca anlamlıdır: yeniden bağlanılıp bağlanılmayacağını belirler.</summary>
    public static T Because<T>(this T exception, TransferFailureCode code, params string[] args) where T : Exception
    {
        exception.Data[typeof(TransferFailure)] = new TransferFailure(code, args);
        return exception;
    }
}
