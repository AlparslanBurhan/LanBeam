using LanBeam.Core.Transfer;

namespace LanBeam.Ui.Localization;

/// <summary>TransferFailureCode metinleri; {0}, {1}: TransferFailure.Args. "Hata: " gibi bir önekten sonra gelir.</summary>
public static partial class Loc
{
    private static readonly Dictionary<TransferFailureCode, (string Tr, string En)> FailureStrings = new()
    {
        [TransferFailureCode.Cancelled] = ("Aktarım iptal edildi.", "The transfer was cancelled."),
        [TransferFailureCode.CancelledByPeer] = ("Karşı taraf aktarımı iptal etti.", "The other side cancelled the transfer."),
        [TransferFailureCode.PausedByPeer] = ("Gönderen duraklattı.", "The sender paused the transfer."),
        [TransferFailureCode.RejectedByPeer] = ("Karşı taraf dosyaları kabul etmedi.", "The other side did not accept the files."),

        [TransferFailureCode.ConnectionLost] = ("Bağlantı koptu.", "The connection was lost."),
        [TransferFailureCode.PathLost] = ("{0} bağlantısı koptu.", "The {0} connection was lost."),
        [TransferFailureCode.ConnectFailed] = ("Karşı cihaza bağlanılamadı.", "Could not connect to the other device."),
        [TransferFailureCode.PeerNotResponding] = (
            "Karşı cihaz yanıt vermiyor. Uykuya geçmiş ya da ağdan çıkmış olabilir.",
            "The other device is not responding. It may be asleep or off the network."),
        [TransferFailureCode.WrongDevice] = (
            "{0} yerine başka bir cihaz yanıt verdi: {1}.",
            "Another device answered instead of {0}: {1}."),
        [TransferFailureCode.UnexpectedMessage] = (
            "Karşı cihazdan beklenmeyen bir yanıt geldi ({0}). İki cihazda da aynı LanBeam sürümünü kullanın.",
            "The other device sent an unexpected reply ({0}). Use the same LanBeam version on both devices."),
        [TransferFailureCode.ProtocolError] = ("Karşı cihazdan geçersiz veri geldi.", "The other device sent invalid data."),

        [TransferFailureCode.PeerIdentityChanged] = (
            "{0} cihazının kimliği değişmiş, güvenlik için aktarım durduruldu. LanBeam o cihazda yeniden kurulduysa cihazı güvenilir listeden silip yeniden eşleştirin.",
            "The identity of {0} has changed, so the transfer was stopped for safety. If LanBeam was reinstalled there, remove the device from the trusted list and pair again."),
        [TransferFailureCode.PeerUnverified] = (
            "Karşı cihaz doğrulanamadı. Biri araya girmeye çalışıyor olabilir, bu yüzden aktarım durduruldu.",
            "The other device could not be verified. Someone may be trying to intercept the connection, so the transfer was stopped."),
        [TransferFailureCode.PeerTooOld] = (
            "{0} cihazındaki LanBeam eski ve güvenli eşleştirmeyi desteklemiyor. İki cihazı da 0.5.0 sürümüne güncelleyin.",
            "{0} runs an old LanBeam that does not support secure pairing. Update both devices to version 0.5.0."),
        [TransferFailureCode.PairingCancelled] = ("Eşleştirmeden vazgeçildi.", "Pairing was cancelled."),
        [TransferFailureCode.PinRejected] = ("Kod {0} kez yanlış girildi, eşleştirme durduruldu.", "The code was entered incorrectly {0} times, so pairing was stopped."),

        [TransferFailureCode.SourceMissing] = ("Bulunamadı: {0}", "Not found: {0}"),
        [TransferFailureCode.SourceUnreadable] = ("{0} okunamadı: {1}", "Could not read {0}: {1}"),
        [TransferFailureCode.ScanFailed] = ("Dosyalar okunamadı: {0}", "Could not read the files: {0}"),
        [TransferFailureCode.SourceChanged] = ("{0} aktarım sırasında değişti. Yeniden gönderin.", "{0} changed during the transfer. Send it again."),
        [TransferFailureCode.WriteFailed] = ("{0} yazılamadı: {1}", "Could not write {0}: {1}"),
        [TransferFailureCode.FinishFailed] = ("Dosyalar geldi ama aktarım tamamlanamadı: {0}", "The files arrived, but the transfer could not be completed: {0}"),

        [TransferFailureCode.PeerNoSpace] = (
            "Karşı cihazın diskinde yeterli yer yok ({0} MB gerekli).",
            "The other device does not have enough disk space ({0} MB needed)."),
        [TransferFailureCode.PeerWriteFailed] = ("Karşı cihaz {0} dosyasını yazamadı: {1}", "The other device could not write {0}: {1}"),
        [TransferFailureCode.PeerFinishFailed] = (
            "Dosyalar gitti ama karşı cihaz aktarımı tamamlayamadı: {0}",
            "The files were sent, but the other device could not complete the transfer: {0}"),
        [TransferFailureCode.PeerGotInvalidData] = (
            "Karşı cihaz gelen verinin geçersiz olduğunu bildirdi.",
            "The other device reported that the data it received is invalid."),
        [TransferFailureCode.PeerGotInvalidOffer] = (
            "Karşı cihaz gönderilen dosya listesini geçersiz buldu.",
            "The other device reported that the file list is invalid."),
        [TransferFailureCode.PeerGotDuplicateName] = (
            "Aynı ada sahip birden çok dosya var, ayrı ayrı gönderin: {0}",
            "Several files have the same name, send them separately: {0}"),
        [TransferFailureCode.PeerCannotUsePath] = (
            "Karşı cihaz bu dosya ya da klasör adını kullanamıyor: {0}",
            "The other device cannot use this file or folder name: {0}"),
        [TransferFailureCode.PeerPairingBusy] = (
            "Karşı cihaz çok sık eşleştirme isteği aldı. {0} saniye sonra yeniden deneyin.",
            "The other device received too many pairing requests. Try again in {0} seconds."),
        [TransferFailureCode.PeerIncompatibleVersion] = (
            "Karşı cihazdaki LanBeam sürümü bununla uyumlu değil. İki cihazı da güncelleyin.",
            "The LanBeam version on the other device is not compatible with this one. Update both devices."),

        [TransferFailureCode.FromPeer] = ("{0}", "{0}"),
        [TransferFailureCode.Other] = ("{0}", "{0}"),
    };

    public static string Describe(TransferFailure failure)
    {
        (string tr, string en) = FailureStrings[failure.Code];
        return string.Format(Culture, CurrentLanguage == "en" ? en : tr, [.. failure.Args]);
    }
}
