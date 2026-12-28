using System.Globalization;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using LanBeam.Core.Protocol;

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

    // Alıcının bildirdikleri: yalnız PeerFailureCodes ile gelir, bu cihazın kendi hatalarıyla karışmaz.
    /// <summary>{0} gereken MB.</summary>
    PeerNoSpace,
    /// <summary>{0} yol, {1} karşı işletim sisteminin nedeni.</summary>
    PeerWriteFailed,
    /// <summary>{0} karşı işletim sisteminin nedeni.</summary>
    PeerFinishFailed,
    PeerGotInvalidData,
    PeerGotInvalidOffer,
    /// <summary>{0} yol.</summary>
    PeerGotDuplicateName,
    /// <summary>{0} yol.</summary>
    PeerCannotUsePath,
    /// <summary>{0} saniye.</summary>
    PeerPairingBusy,
    PeerIncompatibleVersion,

    /// <summary>Karşı cihazın kendi yazdığı metin: {0}.</summary>
    FromPeer,
    /// <summary>İşletim sisteminin hata metni: {0}.</summary>
    Other,
}

public sealed record TransferFailure(TransferFailureCode Code, params string[] Args)
{
    /// <summary>Kablodaki ret metni (0.4.x ile aynı); en sık görülen neden olduğu için koda çevrilir.</summary>
    internal const string RejectedText = "Alıcı transferi reddetti.";

    private const int MaxPeerTextLength = 500;

    /// <summary>Karşı uçtan kabul edilen kodlar. Listede olmayan kod, yerel bir kararın adı olsa bile, yalnız metniyle gösterilir.</summary>
    private static readonly Dictionary<string, (TransferFailureCode Code, int Args, bool IsNumber)> PeerCodes = new()
    {
        [PeerFailureCodes.NoSpace] = (TransferFailureCode.PeerNoSpace, 1, true),
        [PeerFailureCodes.WriteFailed] = (TransferFailureCode.PeerWriteFailed, 2, false),
        [PeerFailureCodes.FinishFailed] = (TransferFailureCode.PeerFinishFailed, 1, false),
        [PeerFailureCodes.InvalidData] = (TransferFailureCode.PeerGotInvalidData, 0, false),
        [PeerFailureCodes.InvalidOffer] = (TransferFailureCode.PeerGotInvalidOffer, 0, false),
        [PeerFailureCodes.DuplicateName] = (TransferFailureCode.PeerGotDuplicateName, 1, false),
        [PeerFailureCodes.InvalidPath] = (TransferFailureCode.PeerCannotUsePath, 1, false),
        [PeerFailureCodes.PairingBusy] = (TransferFailureCode.PeerPairingBusy, 1, true),
        [PeerFailureCodes.IncompatibleVersion] = (TransferFailureCode.PeerIncompatibleVersion, 0, false),
    };

    internal static TransferFailure FromPeer(ErrorMessage message) => FromPeer(message.Message, message.Code, message.Args);

    internal static TransferFailure FromPeer(RejectMessage message) => FromPeer(message.Reason, message.Code, message.Args);

    /// <summary>Alanlar güvenilmezdir; metin de eksik (null) gelebilir. Kod ya da argümanları kurala uymuyorsa metin gösterilir.</summary>
    internal static TransferFailure FromPeer(string? text, string? code = null, string[]? args = null)
    {
        args ??= [];
        if (code is not null && PeerCodes.TryGetValue(code, out var known) && args.Length == known.Args &&
            args.All(a => a is not null && (!known.IsNumber || long.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out _))))
            return new(known.Code, [.. args.Select(Shorten)]);
        return text == RejectedText ? new(TransferFailureCode.RejectedByPeer) : new(TransferFailureCode.FromPeer, Shorten(text ?? ""));
    }

    private static string Shorten(string text) =>
        text.Length <= MaxPeerTextLength ? text : string.Concat(text.AsSpan(0, MaxPeerTextLength), "…");

    internal static TransferFailure From(Exception ex) =>
        ex.Data[typeof(TransferFailure)] as TransferFailure ?? ex switch
        {
            EndOfStreamException or IOException { InnerException: SocketException } => new(TransferFailureCode.ConnectionLost),
            SocketException or AuthenticationException => new(TransferFailureCode.ConnectFailed),
            TimeoutException => new(TransferFailureCode.PeerNotResponding),
            InvalidDataException or JsonException => new(TransferFailureCode.ProtocolError, ex.Message),
            _ => new(TransferFailureCode.Other, ex.Message),
        };

    /// <summary>Alıcının kendi hatasını gönderene bildirdiği mesaj.</summary>
    internal ErrorMessage ToErrorMessage() => Code switch
    {
        TransferFailureCode.WriteFailed => new($"Dosya yazılamadı ({Args[0]}): {Args[1]}", PeerFailureCodes.WriteFailed, Args),
        TransferFailureCode.FinishFailed => new($"Tamamlama hatası: {Args[0]}", PeerFailureCodes.FinishFailed, Args),
        // Diğerlerinde metin, işletim sisteminin verdiği tek ayrıntıdır: kodsuz gider ki kaybolmasın.
        _ => new($"Veri akışı hatası: {string.Join(' ', Args)}",
            Code == TransferFailureCode.ProtocolError ? PeerFailureCodes.InvalidData : null),
    };

    public override string ToString() => $"{Code}({string.Join(", ", Args)})";
}

internal static class TransferFailureExtensions
{
    /// <summary>Nedeni hataya iliştirir. Hatanın türü ayrıca anlamlıdır: yeniden bağlanılıp bağlanılmayacağını belirler.</summary>
    public static T Because<T>(this T exception, TransferFailureCode code, params string[] args) where T : Exception =>
        exception.Because(new TransferFailure(code, args));

    public static T Because<T>(this T exception, TransferFailure failure) where T : Exception
    {
        exception.Data[typeof(TransferFailure)] = failure;
        return exception;
    }
}
