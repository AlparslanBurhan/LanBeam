using LanBeam.Core.Protocol;
using Microsoft.Win32.SafeHandles;

namespace LanBeam.Core.Transfer;

/// <summary>Kaynak dosya okunamadı (kilitli, izin yok, disk çıkarıldı): ağ sorunu değil, yeniden bağlanmak çözmez.</summary>
internal sealed class SourceReadException(Exception inner) : Exception(null, inner);

/// <summary>Bir veri akışının kaynak okuyucusu: açık dosyayı ve parça tamponunu parçalar arasında korur.</summary>
/// <param name="maxChunk">Bu transferin en büyük parçası; tampon ilk okumada bu kadar ayrılır.</param>
internal sealed class SourceReader(ScannedTree tree, int maxChunk) : IDisposable
{
    private byte[] _buffer = [];
    private SafeFileHandle? _file;
    private int _fileId = -1;

    /// <summary>
    /// Parçayı okur. Dönen çerçevenin ilk <see cref="DataFraming.HeaderSize"/> baytı başlığa ayrılmıştır
    /// ve sonraki okumaya kadar geçerlidir.
    /// </summary>
    public async Task<Memory<byte>> ReadFrameAsync(int fileId, long offset, int length, CancellationToken ct)
    {
        FileEntry entry = tree.Files[fileId]; // Scan kimlikleri liste sırasıyla verir
        if (fileId != _fileId)
        {
            _file?.Dispose();
            _file = await OpenAsync(entry, tree.LocalPathsByFileId[fileId], ct).ConfigureAwait(false);
            _fileId = fileId;
            // Onay beklerken ya da kuyrukta büyüyen dosya eski boyutuyla kesilip "tamamlandı" sayılmasın.
            EnsureUnchanged(entry, tree.LocalPathsByFileId[fileId]);
        }

        int frameLength = DataFraming.HeaderSize + length;
        if (_buffer.Length < frameLength)
            _buffer = new byte[Math.Max(frameLength, DataFraming.HeaderSize + maxChunk)];

        int total = DataFraming.HeaderSize;
        while (total < frameLength)
        {
            int read;
            try
            {
                read = RandomAccess.Read(_file!, _buffer.AsSpan(total, frameLength - total), offset + total - DataFraming.HeaderSize);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw Unreadable(entry, ex);
            }
            if (read == 0) // beklenenden kısa
                throw new InvalidDataException().Because(TransferFailureCode.SourceChanged, entry.RelativePath);
            total += read;
        }
        return _buffer.AsMemory(0, frameLength);
    }

    /// <summary>Devamdan önce: değişen kaynak, alıcıdaki eski parçalarla birleşip bozuk dosya üretmesin.</summary>
    public static void EnsureUnchanged(ScannedTree tree)
    {
        foreach (FileEntry f in tree.Files) EnsureUnchanged(f, tree.LocalPathsByFileId[f.Id]);
    }

    private static void EnsureUnchanged(FileEntry f, string localPath)
    {
        var info = new FileInfo(localPath);
        if (!info.Exists || info.Length != f.Size || info.LastWriteTimeUtc.Ticks != f.Modified)
            throw new InvalidDataException().Because(TransferFailureCode.SourceChanged, f.RelativePath);
    }

    /// <summary>Antivirüs/yedekleme dosyayı kısa süre kilitleyebilir: vazgeçmeden önce birkaç kez dener.</summary>
    private static async Task<SafeFileHandle> OpenAsync(FileEntry entry, string path, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.SequentialScan);
            }
            catch (IOException ex) when (attempt < 8 && ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw Unreadable(entry, ex);
            }
        }
    }

    private static SourceReadException Unreadable(FileEntry entry, Exception ex) =>
        new SourceReadException(ex).Because(TransferFailureCode.SourceUnreadable, entry.RelativePath, ex.Message);

    public void Dispose() => _file?.Dispose();
}
