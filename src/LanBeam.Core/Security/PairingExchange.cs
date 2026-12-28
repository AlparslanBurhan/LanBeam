using System.Security.Cryptography;
using LanBeam.Core.Protocol;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement.JPake;
using Org.BouncyCastle.Math;

namespace LanBeam.Core.Security;

/// <summary>
/// Tek bir PIN tahmini için J-PAKE (3072 bit) turu. Kabloya yazılanlar PIN'i çevrimdışı sınamaya yetmez;
/// araya giren biri tur başına yalnız bir PIN deneyebilir. Her tur yeni nesne ister.
/// </summary>
/// <remarks>
/// Taraf kimlikleri rol + bu ucun TLS'te gördüğü iki parmak izidir ve hem bilgi ispatlarına hem son onaya girer.
/// Kimlik kablodan okunmaz, burada hesaplanır: iki uç farklı sertifika görüyorsa ya da mesaj yansıtılıyorsa tur düşer.
/// </remarks>
internal sealed class PairingExchange
{
    public const int MaxAttempts = 3;

    // Boyutlar BouncyCastle'a girmeden sınırlanır: 2 MB'lık bir üs, işlemciyi eşleşmeden önce kilitlerdi.
    private const int MaxElementBytes = 3072 / 8;
    private const int MaxScalarBytes = 32;

    private readonly string _peerId;
    private readonly JPakeParticipant _self;
    private BigInteger? _key;

    public PairingExchange(bool isSender, string pin, string ownFingerprint, string peerFingerprint)
    {
        string fingerprints = (isSender ? $"{ownFingerprint}|{peerFingerprint}" : $"{peerFingerprint}|{ownFingerprint}").ToUpperInvariant();
        string sender = $"lanbeam-pairing-1|sender|{fingerprints}", receiver = $"lanbeam-pairing-1|receiver|{fingerprints}";
        _peerId = isSender ? receiver : sender;
        _self = new JPakeParticipant(isSender ? sender : receiver, pin.ToCharArray(), JPakePrimeOrderGroups.NIST_3072);
    }

    public static string GeneratePin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    public PairingRound1 CreateRound1()
    {
        JPakeRound1Payload p = _self.CreateRound1PayloadToSend();
        return new PairingRound1(ToWire(p.Gx1, p.KnowledgeProofForX1), ToWire(p.Gx2, p.KnowledgeProofForX2));
    }

    public PairingValue CreateRound2()
    {
        JPakeRound2Payload p = _self.CreateRound2PayloadToSend();
        return ToWire(p.A, p.KnowledgeProofForX2s);
    }

    /// <exception cref="InvalidOperationException">İki uç farklı sertifika görüyor ya da mesaj bozuk; PIN'le ilgisi yok.</exception>
    public void AcceptRound1(PairingRound1? round) => Verify(() =>
        _self.ValidateRound1PayloadReceived(new JPakeRound1Payload(_peerId,
            Element(round?.X1?.Value), Element(round?.X2?.Value), Proof(round?.X1), Proof(round?.X2))));

    /// <inheritdoc cref="AcceptRound1"/>
    public void AcceptRound2(PairingValue? value)
    {
        Verify(() => _self.ValidateRound2PayloadReceived(new JPakeRound2Payload(_peerId, Element(value?.Value), Proof(value))));
        _key = _self.CalculateKeyingMaterial();
        // Hemen üretilir: BouncyCastle karşı onayı doğruladıktan sonra kendininkini üretmez.
        // Etiket işaretli sayıdır (negatif olabilir); işaretiyle taşınır.
        Confirmation = _self.CreateRound3PayloadToSend(_key).MacTag.ToByteArray();
    }

    /// <summary>Bu ucun anahtar onayı; 2. tur kabul edilince hazırdır.</summary>
    public byte[] Confirmation { get; private set; } = [];

    /// <summary>false: karşı taraf başka bir PIN kullandı.</summary>
    public bool VerifyConfirmation(byte[]? tag)
    {
        if (tag is null || tag.Length is 0 or > MaxScalarBytes) return false;
        try
        {
            _self.ValidateRound3PayloadReceived(new JPakeRound3Payload(_peerId, new BigInteger(tag)), _key!);
            return true;
        }
        catch (CryptoException) { return false; }
    }

    private static PairingValue ToWire(BigInteger value, BigInteger[] proof) =>
        new(value.ToByteArrayUnsigned(), proof[0].ToByteArrayUnsigned(), proof[1].ToByteArrayUnsigned());

    private static BigInteger[] Proof(PairingValue? value) =>
        [Element(value?.Commitment), Read(value?.Response, MaxScalarBytes)];

    private static BigInteger Element(byte[]? bytes) => Read(bytes, MaxElementBytes);

    private static BigInteger Read(byte[]? bytes, int maxBytes) =>
        bytes is not null && bytes.Length > 0 && bytes.Length <= maxBytes
            ? new BigInteger(1, bytes)
            : throw new CryptoException("Eşleştirme değeri eksik ya da boyutu geçersiz.");

    private static void Verify(Action check)
    {
        try { check(); }
        catch (CryptoException ex)
        {
            throw new InvalidOperationException(
                "Karşı taraf doğrulanamadı (araya girme girişimi olabilir). Eşleştirme durduruldu.", ex);
        }
    }
}
