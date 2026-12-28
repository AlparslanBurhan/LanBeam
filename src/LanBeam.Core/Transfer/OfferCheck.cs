using LanBeam.Core.Protocol;

namespace LanBeam.Core.Transfer;

/// <summary>Teklifin kabulden önceki denetimi. Dönen mesaj gönderene yollanır.</summary>
internal static class OfferCheck
{
    private static readonly RejectMessage WrongTotal =
        new("Teklifteki toplam boyut dosyalarla uyuşmuyor.", PeerFailureCodes.InvalidOffer);

    /// <summary>Teklifi kabul etmeden önce doğrular. Sorun yoksa null döner.</summary>
    public static RejectMessage? Validate(TransferOffer offer, string destination)
    {
        if (offer.Files.Count == 0 && offer.EmptyDirectories.Count == 0)
            return new("Boş teklif.", PeerFailureCodes.InvalidOffer);

        if (offer.Files.Any(f => f.Size < 0))
            return new("Geçersiz dosya boyutu (negatif).", PeerFailureCodes.InvalidOffer);

        // Onay penceresi ve disk alanı denetimi TotalBytes'a dayanır; dosyaların gerçek toplamı olmalı.
        long total = 0;
        foreach (FileEntry f in offer.Files)
        {
            if (f.Size > offer.TotalBytes - total)
                return WrongTotal;
            total += f.Size;
        }
        if (total != offer.TotalBytes)
            return WrongTotal;

        // Yinelenen fileId → alıcıda sessiz veri kaybına yol açar; reddet.
        if (offer.Files.Select(f => f.Id).Distinct().Count() != offer.Files.Count)
            return new("Teklifte yinelenen dosya kimliği var.", PeerFailureCodes.InvalidOffer);

        // Aynı yola düşen iki dosya birbirini sessizce ezer (0.4.0, farklı klasörlerden aynı adlı
        // dosyaları böyle gönderiyor; büyük/küçük harfe duyarsız diskte "A.txt" ile "a.txt" de aynıdır).
        var paths = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        if (offer.Files.FirstOrDefault(f => !paths.Add(f.RelativePath)) is { } twin)
            return new($"Teklifte aynı ada sahip birden çok dosya var, ayrı ayrı gönderin: {twin.RelativePath}",
                PeerFailureCodes.DuplicateName, [twin.RelativePath]);

        // Yol hatası transfer ortasında değil, baştan anlaşılır bir nedenle reddedilsin.
        foreach (string path in offer.Files.Select(f => f.RelativePath).Concat(offer.EmptyDirectories))
        {
            try { FileTreeScanner.ResolveDestinationPath(destination, path); }
            catch (InvalidDataException ex)
            {
                return new(ex.Message, PeerFailureCodes.InvalidPath, [path]);
            }
        }

        return null;
    }

    /// <summary>Hedef diskte yeterli boş alan var mı? (Devasa boyut bildirip diski doldurmayı engeller.)</summary>
    public static RejectMessage? CheckFreeSpace(string destination, long needed)
    {
        try
        {
            // macOS/Linux'ta kök hep "/" olduğundan harici disk yerine sistem diski ölçülürdü;
            // orada DriveInfo klasör yolunu kabul edip onun bulunduğu birimi verir.
            string full = Path.GetFullPath(destination);
            string? root = OperatingSystem.IsWindows() ? Path.GetPathRoot(full) : full;
            if (!string.IsNullOrEmpty(root))
            {
                long free = new DriveInfo(root).AvailableFreeSpace;
                // %2 pay bırak.
                if (needed > free - free / 50)
                {
                    long megabytes = needed / (1024 * 1024);
                    return new($"Hedef diskte yeterli alan yok ({megabytes} MB gerekli).", PeerFailureCodes.NoSpace, [$"{megabytes}"]);
                }
            }
        }
        catch (Exception)
        {
            // Boş alan belirlenemedi (ör. ağ yolu): engelleme, transfere izin ver.
        }
        return null;
    }
}
