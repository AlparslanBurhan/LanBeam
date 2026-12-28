namespace LanBeam.Core.Protocol;

/// <summary>Kontrol kanalı mesaj tipleri.</summary>
public static class MessageTypes
{
    public const string Hello = "hello";
    public const string HelloAck = "hello-ack";

    public const string PairingRequired = "pairing-required";
    // Sıra: start (alıcı) → answer (gönderen, PIN girildi) → reply (alıcı) → confirm (gönderen) → ok ya da fail (alıcı)
    public const string PairingStart = "pairing-start";
    public const string PairingAnswer = "pairing-answer";
    public const string PairingReply = "pairing-reply";
    public const string PairingConfirm = "pairing-confirm";
    public const string PairingOk = "pairing-ok";
    public const string PairingFail = "pairing-fail";

    public const string Offer = "offer";
    public const string Accept = "accept";
    public const string Reject = "reject";

    public const string Avatar = "avatar";
    public const string Progress = "progress";
    public const string Resend = "resend";
    public const string Complete = "complete";
    public const string Cancel = "cancel";
    /// <summary>Gönderen duraklattı: alıcı oturumu kapatır ama sormadan devam edilebilir kaydı tutar.</summary>
    public const string Pause = "pause";
    public const string Error = "error";
}

public static class ConnectionPurpose
{
    public const string Control = "control";
    public const string Data = "data";
    public const string Avatar = "avatar";
    /// <summary>Kontrol bağlantısını taşıyan yol koptu; süren oturuma başka yoldan yenisi bağlanıyor.</summary>
    public const string Reattach = "reattach";
}

/// <param name="MultiPath">Gönderen, yolu kopan oturumu öbür yoldan sürdürebilir (0.5.0+). Eski sürüm alanı yok sayar.</param>
/// <param name="Lane">Veri bağlantısının ait olduğu yolun sırası.</param>
/// <param name="Pairing">Desteklenen eşleştirme sürümü; 0 = PAKE öncesi (0.4.x).</param>
public sealed record HelloMessage(
    int ProtocolVersion,
    string Purpose,
    string DeviceId,
    string DeviceName,
    string? SessionId = null,
    string? DataToken = null,
    bool MultiPath = false,
    int Lane = 0,
    int Pairing = 0);

public sealed record HelloAckMessage(string DeviceId, string DeviceName, bool Trusted, bool MultiPath = false, int Pairing = 0);

/// <param name="Modified">Kaynağın son yazılma zamanı (UTC tick); aynı boyutta değişen içerik resume'da birleştirilmesin.</param>
public sealed record FileEntry(int Id, string RelativePath, long Size, long Modified = 0);

/// <summary>Gönderilecek içeriğin tam metadata'sı.</summary>
public sealed record TransferOffer(
    string TransferId,
    string DisplayName,
    long TotalBytes,
    int FileCount,
    List<FileEntry> Files,
    List<string> EmptyDirectories);

public sealed record AcceptMessage(
    string SessionId,
    string DataToken,
    int StreamCount,
    /// <summary>Resume: fileId → tamamlanmış chunk indeksleri (gönderen bunları atlar).</summary>
    Dictionary<int, int[]>? CompletedChunks = null);

public sealed record RejectMessage(string Reason);

/// <param name="Lanes">Yol sırası → o yoldan gelen bayt; yalnız iki uç da çok yolu destekliyorsa dolu.</param>
public sealed record ProgressMessage(long BytesReceived, Dictionary<int, long>? Lanes = null);

/// <summary>Hash uyuşmazlığı olan parçaların yeniden gönderim isteği.</summary>
public sealed record ResendMessage(List<ChunkRef> Chunks);

public sealed record ChunkRef(int FileId, long Offset, int Length);

/// <summary>J-PAKE grup elemanı ve üssünü bilme ispatı.</summary>
public sealed record PairingValue(byte[] Value, byte[] Commitment, byte[] Response);

public sealed record PairingRound1(PairingValue X1, PairingValue X2);

public sealed record PairingAnswerMessage(PairingRound1 Round1, PairingValue Round2);

/// <summary>Anahtar onayı: gönderen "confirm", alıcı "ok" ile yollar.</summary>
public sealed record PairingConfirmMessage(byte[] Tag);

public sealed record ErrorMessage(string Message);

/// <summary>Avatar yanıtı: özel fotoğraf varsa PNG bayları, yoksa yalnızca etiket.</summary>
public sealed record AvatarMessage(string Tag, string? PngBase64);
