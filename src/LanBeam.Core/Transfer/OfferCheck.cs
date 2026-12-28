using LanBeam.Core.Protocol;

namespace LanBeam.Core.Transfer;

/// <summary>Teklifin kabulden önceki denetimi. Dönen metin ret nedeni olarak kabloya yazılır.</summary>
internal static class OfferCheck
{
    /// <summary>Teklifi kabul etmeden önce doğrular. Sorun varsa reddetme nedenini, yoksa null döner.</summary>
    public static string? Validate(TransferOffer offer, string destination)
    {
        if (offer.Files.Count == 0 && offer.EmptyDirectories.Count == 0)
            return "Boş teklif.";

        if (offer.Files.Any(f => f.Size < 0))
            return "Geçersiz dosya boyutu (negatif).";

        // Onay penceresi ve disk alanı denetimi TotalBytes'a dayanır; dosyaların gerçek toplamı olmalı.
        long total = 0;
        foreach (FileEntry f in offer.Files)
        {
            if (f.Size > offer.TotalBytes - total)
                return "Teklifteki toplam boyut dosyalarla uyuşmuyor.";
            total += f.Size;
        }
        if (total != offer.TotalBytes)
            return "Teklifteki toplam boyut dosyalarla uyuşmuyor.";

        // Yinelenen fileId → alıcıda sessiz veri kaybına yol açar; reddet.
        if (offer.Files.Select(f => f.Id).Distinct().Count() != offer.Files.Count)
            return "Teklifte yinelenen dosya kimliği var.";

        // Aynı yola düşen iki dosya birbirini sessizce ezer (0.4.0, farklı klasörlerden aynı adlı
        // dosyaları böyle gönderiyor; büyük/küçük harfe duyarsız diskte "A.txt" ile "a.txt" de aynıdır).
        var paths = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        if (offer.Files.FirstOrDefault(f => !paths.Add(f.RelativePath)) is { } twin)
            return $"Teklifte aynı ada sahip birden çok dosya var, ayrı ayrı gönderin: {twin.RelativePath}";

        // Yol hatası transfer ortasında değil, baştan anlaşılır bir nedenle reddedilsin.
        try
        {
            foreach (string path in offer.Files.Select(f => f.RelativePath).Concat(offer.EmptyDirectories))
                FileTreeScanner.ResolveDestinationPath(destination, path);
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }

        return null;
    }

    /// <summary>Hedef diskte yeterli boş alan var mı? (Devasa boyut bildirip diski doldurmayı engeller.)</summary>
    public static string? CheckFreeSpace(string destination, long needed)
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
                    return $"Hedef diskte yeterli alan yok ({needed / (1024 * 1024)} MB gerekli).";
            }
        }
        catch (Exception)
        {
            // Boş alan belirlenemedi (ör. ağ yolu): engelleme, transfere izin ver.
        }
        return null;
    }
}
