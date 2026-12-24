using LanBeam.Core.Protocol;

namespace LanBeam.Core.Transfer;

/// <summary>Seçilen dosya/klasörlerden transfer metadata'sı ve yerel yol eşlemesi üretir.</summary>
public sealed class ScannedTree
{
    public required string DisplayName { get; init; }
    public required List<FileEntry> Files { get; init; }
    public required List<string> EmptyDirectories { get; init; }
    public required Dictionary<int, string> LocalPathsByFileId { get; init; }
    public long TotalBytes => Files.Sum(f => f.Size);
}

public static class FileTreeScanner
{
    /// <summary>
    /// Yollar dosya ya da klasör olabilir. Klasörler içeriğiyle birlikte, klasör adı kök olacak
    /// şekilde eklenir. Göreli yollar '/' ayraçlıdır (platformdan bağımsız).
    /// </summary>
    public static ScannedTree Scan(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            throw new ArgumentException("En az bir yol gerekli.", nameof(paths));

        var files = new List<FileEntry>();
        var emptyDirs = new List<string>();
        var localPaths = new Dictionary<int, string>();
        // Farklı klasörlerden seçilen aynı adlı öğeler alıcıda tek dosyaya düşüp birbirini ezmesin.
        var rootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int nextId = 0;

        foreach (string raw in paths)
        {
            string path = Path.GetFullPath(raw);

            if (File.Exists(path))
            {
                AddFile(path, UniqueName(Path.GetFileName(path), rootNames), files, localPaths, ref nextId);
            }
            else if (Directory.Exists(path))
            {
                var root = new DirectoryInfo(path);
                string real = IsLink(root) ? root.ResolveLinkTarget(returnFinalTarget: true)!.FullName : path;
                ScanDirectory(path, UniqueName(RootName(path), rootNames), [Path.TrimEndingDirectorySeparator(real)],
                    files, emptyDirs, localPaths, ref nextId);
            }
            else
            {
                throw new FileNotFoundException("Yol bulunamadı.", path);
            }
        }

        return new ScannedTree
        {
            DisplayName = DisplayName(paths),
            Files = files,
            EmptyDirectories = emptyDirs,
            LocalPathsByFileId = localPaths,
        };
    }

    public static string DisplayName(IReadOnlyList<string> paths) =>
        RootName(Path.GetFullPath(paths[0])) + (paths.Count > 1 ? $" (+{paths.Count - 1})" : "");

    /// <summary>Sürücü kökünün ("E:\") adı yoktur; alıcı ':' içeren yolu reddettiği için harfi kullanılır.</summary>
    private static string RootName(string path)
    {
        string name = string.Concat(new DirectoryInfo(path).Name.Split(Path.GetInvalidFileNameChars()));
        return name.Length > 0 ? name : "Disk";
    }

    private static string UniqueName(string name, HashSet<string> used)
    {
        string candidate = name;
        for (int n = 2; !used.Add(candidate); n++)
            candidate = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
        return candidate;
    }

    private static bool IsLink(FileSystemInfo info) =>
        (info.Attributes & FileAttributes.ReparsePoint) != 0 && info.LinkTarget is not null;

    private static bool AddFile(string path, string relativePath, List<FileEntry> files,
        Dictionary<int, string> localPaths, ref int nextId)
    {
        var info = new FileInfo(path);
        // Sembolik bağın kendi boyutu içeriğinki değildir (Windows'ta 0): hedefini gönder, kopuk bağı atla.
        if (IsLink(info))
        {
            if (info.ResolveLinkTarget(returnFinalTarget: true) is not FileInfo { Exists: true } target) return false;
            info = target;
        }
        files.Add(new FileEntry(nextId, relativePath, info.Length, info.LastWriteTimeUtc.Ticks));
        localPaths[nextId] = info.FullName;
        nextId++;
        return true;
    }

    /// <summary>Sürücü kökünde işletim sisteminin kendi klasörleri: okunamaz ve kullanıcı verisi değildir.</summary>
    private static readonly HashSet<string> VolumeSystemFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "System Volume Information", "$RECYCLE.BIN", ".Trashes", ".Spotlight-V100", ".fseventsd",
    };

    /// <param name="ancestors">Kökten buraya kadarki klasörlerin gerçek yolları (son öğe bu klasör).</param>
    private static void ScanDirectory(string dir, string relativePrefix, List<string> ancestors, List<FileEntry> files,
        List<string> emptyDirs, Dictionary<int, string> localPaths, ref int nextId)
    {
        bool any = false;

        foreach (string file in Directory.EnumerateFiles(dir))
        {
            any |= AddFile(file, $"{relativePrefix}/{Path.GetFileName(file)}", files, localPaths, ref nextId);
        }

        foreach (string path in Directory.EnumerateDirectories(dir))
        {
            var sub = new DirectoryInfo(path);
            if (ancestors.Count == 1 && VolumeSystemFolders.Contains(sub.Name)) continue;

            string real = Path.Combine(ancestors[^1], sub.Name);
            if (IsLink(sub))
            {
                // Windows'un gizli uyumluluk kavşakları ("Belgeler\My Music") listelenemez, içerik de değildir.
                const FileAttributes legacy = FileAttributes.Hidden | FileAttributes.System;
                if ((sub.Attributes & legacy) == legacy ||
                    sub.ResolveLinkTarget(returnFinalTarget: true) is not { Exists: true } target) continue;
                real = Path.TrimEndingDirectorySeparator(target.FullName);
                // Kendi üst klasörüne dönen bağlantı: içeriği zaten gidiyor, izlenirse tarama bitmez.
                if (ancestors.Contains(real, StringComparer.OrdinalIgnoreCase)) continue;
            }

            any = true;
            ancestors.Add(real);
            ScanDirectory(path, $"{relativePrefix}/{sub.Name}", ancestors, files, emptyDirs, localPaths, ref nextId);
            ancestors.RemoveAt(ancestors.Count - 1);
        }

        if (!any)
            emptyDirs.Add(relativePrefix);
    }

    /// <summary>
    /// Göreli yolu hedef klasör altına güvenle çevirir. Yol kaçışlarını (.., mutlak yol, sürücü)
    /// reddeder — kötü niyetli gönderenin hedef klasör dışına yazmasını engeller.
    /// </summary>
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string ResolveDestinationPath(string destinationRoot, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new InvalidDataException("Boş göreli yol.");
        // ".." bileşeni aşağıdaki bileşen denetiminde reddedilir; "rapor..v2.pdf" gibi adlar geçerlidir.
        if (Path.IsPathRooted(relativePath) || relativePath.Contains(':'))
            throw new InvalidDataException($"Güvensiz göreli yol reddedildi: {relativePath}");

        // Her yol bileşenini ayrı ayrı doğrula: ayrılmış Windows aygıt adları (CON, PRN…),
        // sondaki nokta/boşluk ve geçersiz karakterler yazımı beklenmedik yere yönlendirebilir.
        foreach (string segment in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = segment.TrimEnd('.', ' ');
            if (trimmed.Length == 0 || trimmed != segment)
                throw new InvalidDataException($"Güvensiz yol bileşeni reddedildi: {segment}");

            string baseName = Path.GetFileNameWithoutExtension(segment);
            if (ReservedNames.Contains(baseName) || ReservedNames.Contains(segment))
                throw new InvalidDataException($"Ayrılmış aygıt adı reddedildi: {segment}");

            if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException($"Geçersiz karakter içeren yol bileşeni: {segment}");
        }

        string full = Path.GetFullPath(Path.Combine(destinationRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        string rootFull = Path.GetFullPath(destinationRoot + Path.DirectorySeparatorChar);
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Hedef klasör dışına çıkan yol reddedildi: {relativePath}");

        return full;
    }
}
