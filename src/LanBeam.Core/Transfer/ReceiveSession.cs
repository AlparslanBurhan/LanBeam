using System.Buffers;
using System.Collections.Concurrent;
using LanBeam.Core.Network;
using LanBeam.Core.Protocol;
using Microsoft.Win32.SafeHandles;

namespace LanBeam.Core.Transfer;

/// <summary>
/// Alıcı tarafında aktif bir transfer oturumu. Paralel veri akışlarından gelen parçaları
/// doğrular, dosyalara offset bazlı yazar, tamamlanma ve resume durumunu izler.
/// </summary>
public sealed class ReceiveSession : IDisposable
{
    private sealed class FileSlot
    {
        public required FileEntry Entry { get; init; }
        public required string LocalPath { get; init; }
        public required int TotalChunks { get; init; }
        /// <summary>Tamamlanmış parça indeksi → doğrulanmış xxHash3.</summary>
        public readonly Dictionary<int, ulong> Done = [];
        /// <summary>Şu an yazılan parçalar: iki yoldan gelen aynı parçanın ikincisi, kapanmış dosyaya yazmaya kalkmasın.</summary>
        public readonly HashSet<int> Writing = [];
        public readonly object Gate = new();
        public SafeFileHandle? Handle;
        public bool Counted;
        /// <summary>Tutamaç kapandığı andaki damga; dosya açıkken null (yazma zamanı henüz kesin değil).</summary>
        public FileStamp? Stamp;
    }

    /// <summary>Süren alımların kök adları: henüz diske yazılmamış bir adı ikinci bir alım kapmasın.</summary>
    private static readonly HashSet<string> ReservedRoots = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<int, FileSlot> _slots = new();
    private readonly TransferOffer _offer;
    private readonly List<ChunkRef> _pendingResend = [];
    private readonly object _resendGate = new();
    private readonly TaskCompletionSource<string?> _outcome =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _abort = new();
    /// <summary>Kayıt dosyası, sonuç ve kullanıcı sayacı birlikte değişir.</summary>
    private readonly object _stateGate = new();

    private readonly Dictionary<string, string> _rootRenames;
    private readonly List<string> _reservedRoots = [];
    private readonly string _signature;
    private int _remainingFiles;
    private bool _autoResume = true;
    private int _sentinelsSeen;
    private int _expectedSentinels;
    private int _finalized;
    private bool _disposed;
    /// <summary>Oturum sahibi + çalışan veri akışları; sıfırlanınca dosyalar kapanır.</summary>
    private int _users = 1;

    public string SessionId { get; } = Guid.NewGuid().ToString("N");
    public string DataToken { get; } = Guid.NewGuid().ToString("N");
    public string DestinationRoot { get; }
    public string SenderFingerprint { get; }
    public int StreamCount { get; }
    public TransferHandle Handle { get; }
    public string PartialPath { get; }

    /// <summary>Henüz diskte yer kaplamayan bayt sayısı (devamda önceden ayrılmış dosyalar düşülür).</summary>
    public long BytesNeededOnDisk { get; }

    /// <summary>null = başarı, aksi halde hata nedeni.</summary>
    public Task<string?> Completion => _outcome.Task;

    /// <summary>Hata bu cihazdan kaynaklandı (disk dolu, yazma izni yok): yeniden bağlanmak çözmez.</summary>
    public bool IsLocalFailure { get; private set; }

    /// <summary>Dosya tutamaçları kapandı; aynı hedefe yeni oturum açılabilir.</summary>
    public Task Closed => _closed.Task;

    /// <summary>Eksik/bozuk parçaların gönderenden yeniden istenmesi gerekiyor.</summary>
    public event Action<List<ChunkRef>>? ResendNeeded;

    /// <summary>Gönderen, yolu kopan oturumu öbür yoldan sürdürebiliyor (0.5.0+).</summary>
    internal bool SenderIsMultiPath { get; init; }

    private readonly Dictionary<int, TransferLane> _lanes = [];
    private List<ChunkRef>? _unansweredResend;

    /// <summary>Birden çok yol kullanıldıysa tek yolun kopması oturumu bitirmez.</summary>
    internal bool SurvivesPathLoss
    {
        get { lock (_lanes) return SenderIsMultiPath && _lanes.Count > 1; }
    }

    /// <summary>Veri bağlantısının yolunu kaydeder; aynı yolun akışları tek kayıt paylaşır.</summary>
    internal TransferLane JoinLane(int id, DevicePath path)
    {
        lock (_lanes)
        {
            if (!_lanes.TryGetValue(id, out TransferLane? lane))
            {
                _lanes[id] = lane = new TransferLane(path);
                Handle.Lanes = _lanes.OrderBy(l => l.Key).Select(l => l.Value).ToList();
            }
            return lane;
        }
    }

    internal Dictionary<int, long> LaneBytes()
    {
        lock (_lanes) return _lanes.ToDictionary(l => l.Key, l => l.Value.BytesTransferred);
    }

    /// <summary>Kontrol bağlantısı yenilendi: eskisiyle kaybolmuş olabilecek yeniden gönderim isteğini yineler.</summary>
    internal void RepeatResendRequest()
    {
        List<ChunkRef>? request;
        lock (_resendGate) request = _unansweredResend;
        if (request is not null) ResendNeeded?.Invoke(request);
    }

    public ReceiveSession(TransferOffer offer, string destinationRoot, string senderFingerprint,
        int streamCount, TransferHandle handle, string partialPath)
    {
        _offer = offer;
        DestinationRoot = destinationRoot;
        SenderFingerprint = senderFingerprint;
        StreamCount = streamCount;
        Handle = handle;
        PartialPath = partialPath;
        _expectedSentinels = streamCount;
        _signature = PartialState.ComputeSignature(offer.Files);

        Directory.CreateDirectory(destinationRoot);

        PartialState? resume = PartialState.TryLoad(partialPath);
        if (resume is not null && !IsSameResume(resume))
            resume = null;
        // Yeni transfer hedefteki aynı adlı dosya/klasörü ezmesin; devamda eski eşleme korunur.
        HashSet<string> roots = offer.Files.Select(f => f.RelativePath).Concat(offer.EmptyDirectories)
            .Select(TopLevel).ToHashSet();
        lock (ReservedRoots)
        {
            _rootRenames = resume?.RootRenames ?? PickRootRenames(destinationRoot, roots, roots);
            if (resume is not null)
            {
                // Duraklamadayken aynı ada başka bir dosya konduysa (hiç parçamız yok, boyutu da
                // bizim ön tahsisimiz değil) onu ezme; bu dosya yeni bir adla sürsün.
                IEnumerable<string> foreign = offer.Files
                    .Where(f => !f.RelativePath.Contains('/') && !resume.CompletedChunkHashesByPath.ContainsKey(f.RelativePath) &&
                                new FileInfo(Path.Combine(destinationRoot, MapPath(f.RelativePath))) is { Exists: true } info &&
                                info.Length > 0 && info.Length != f.Size)
                    .Select(f => f.RelativePath);
                foreach ((string name, string renamed) in PickRootRenames(destinationRoot, foreign.ToList(), roots))
                    _rootRenames[name] = renamed;
            }
            foreach (string root in roots)
            {
                string full = Path.GetFullPath(Path.Combine(destinationRoot, MapPath(root)));
                if (ReservedRoots.Add(full)) _reservedRoots.Add(full);
            }
        }
        long resumedBytes = 0;

        foreach (FileEntry file in offer.Files)
        {
            var slot = new FileSlot
            {
                Entry = file,
                LocalPath = FileTreeScanner.ResolveDestinationPath(destinationRoot, MapPath(file.RelativePath)),
                TotalChunks = ChunkPlanner.TotalChunkCount(file.Size),
            };

            if (resume is not null &&
                resume.CompletedChunkHashesByPath.TryGetValue(file.RelativePath, out var doneHashes) &&
                File.Exists(slot.LocalPath))
            {
                // Dosya kayıttan beri dokunulmadıysa parçalara güven; değiştiyse her "tamamlanmış"
                // parçayı hash'iyle yeniden doğrula, bozuk/kurcalanmış olanı yeniden indir.
                slot.Stamp = FileStamp.Of(slot.LocalPath);
                bool untouched = resume.Stamps.TryGetValue(file.RelativePath, out FileStamp? stamp) &&
                                 stamp == slot.Stamp;
                foreach ((int index, ulong expectedHash) in doneHashes)
                {
                    if (index < 0 || index >= slot.TotalChunks) continue;
                    if ((untouched || VerifyChunkOnDisk(slot, index, expectedHash)) && slot.Done.TryAdd(index, expectedHash))
                        resumedBytes += ChunkLength(file.Size, index);
                }
            }

            if (slot.TotalChunks > 0 && slot.Done.Count == slot.TotalChunks)
                slot.Counted = true;

            _slots[file.Id] = slot;
            if (File.Exists(slot.LocalPath))
                BytesNeededOnDisk -= Math.Min(new FileInfo(slot.LocalPath).Length, file.Size);
        }
        BytesNeededOnDisk += offer.TotalBytes;

        _remainingFiles = _slots.Values.Count(s => s.TotalChunks > 0 && !s.Counted);
        Handle.SetBytes(resumedBytes);
        Handle.TotalBytes = offer.TotalBytes;
        Handle.FileCount = offer.FileCount;
    }

    private static string TopLevel(string relativePath) =>
        relativePath.IndexOf('/') is var i and >= 0 ? relativePath[..i] : relativePath;

    private string MapPath(string relativePath)
    {
        string top = TopLevel(relativePath);
        return _rootRenames.TryGetValue(top, out string? renamed) ? renamed + relativePath[top.Length..] : relativePath;
    }

    /// <summary>Hedefte zaten olan kök öğelere Windows Gezgini gibi "ad (2).uzantı" verir.</summary>
    private static Dictionary<string, string> PickRootRenames(string root, IEnumerable<string> names, HashSet<string> topLevels)
    {
        var renames = new Dictionary<string, string>();
        foreach (string name in names.Where(Taken))
        {
            string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
            for (int n = 2; ; n++)
            {
                string candidate = $"{stem} ({n}){ext}";
                if (!Taken(candidate) && !topLevels.Contains(candidate) && !renames.ContainsValue(candidate))
                {
                    renames[name] = candidate;
                    break;
                }
            }
        }
        return renames;

        bool Taken(string n)
        {
            string full = Path.GetFullPath(Path.Combine(root, n));
            return ReservedRoots.Contains(full) || File.Exists(full) || Directory.Exists(full);
        }
    }

    /// <summary>Kayıt bu içeriğe, bu gönderene ve bu hedef klasöre mi ait?</summary>
    private bool IsSameResume(PartialState s) =>
        s.Signature == _signature &&
        string.Equals(s.SenderFingerprint, SenderFingerprint, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.GetFullPath(s.DestinationRoot), Path.GetFullPath(DestinationRoot),
            StringComparison.OrdinalIgnoreCase);

    private static long ChunkLength(long fileSize, int chunkIndex)
    {
        long offset = (long)chunkIndex * ProtocolConstants.ChunkSize;
        return Math.Min(ProtocolConstants.ChunkSize, fileSize - offset);
    }

    /// <summary>Diskteki bir parçayı okuyup xxHash3'ünü beklenen değerle karşılaştırır.</summary>
    private static bool VerifyChunkOnDisk(FileSlot slot, int index, ulong expectedHash)
    {
        try
        {
            long offset = (long)index * ProtocolConstants.ChunkSize;
            int len = (int)ChunkLength(slot.Entry.Size, index);
            using SafeFileHandle h = File.OpenHandle(slot.LocalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (RandomAccess.GetLength(h) < offset + len)
                return false;

            byte[] buf = ArrayPool<byte>.Shared.Rent(len);
            try
            {
                int total = 0;
                while (total < len)
                {
                    int r = RandomAccess.Read(h, buf.AsSpan(total, len - total), offset + total);
                    if (r == 0) return false;
                    total += r;
                }
                return DataFraming.Hash(buf.AsSpan(0, len)) == expectedHash;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buf);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Accept mesajına konacak resume bilgisi: fileId → tamamlanmış chunk indeksleri. 0.4.0 gönderen
    /// 2 MB'tan büyük Accept'i reddedip her denemede düştüğü için liste o sınırda kesilir (en çok bayt
    /// kazandıran dosyalar önce); listeye sığmayan parçalar yeniden gelir ve yazılmadan atlanır.
    /// </summary>
    public Dictionary<int, int[]> GetResumeCompletedChunks(int maxJsonBytes = ProtocolConstants.MaxControlFrame - 4096)
    {
        var result = new Dictionary<int, int[]>();
        foreach ((int id, FileSlot slot) in _slots.OrderByDescending(s => s.Value.Done.Count).ThenByDescending(s => s.Value.Entry.Size))
        {
            int[] done;
            lock (slot.Gate) done = slot.Done.Keys.ToArray();
            if (done.Length == 0) break;

            maxJsonBytes -= Digits(id) + 6 + done.Sum(i => Digits(i) + 1); // "id":[i,i],
            if (maxJsonBytes < 0) break;
            result[id] = done;
        }
        return result;

        static int Digits(int n) => n < 10 ? 1 : 1 + Digits(n / 10);
    }

    /// <summary>Bir veri bağlantısını sonuna kadar tüketir. Her akış için ayrı çağrılır.</summary>
    public async Task RunDataStreamAsync(Stream stream, CancellationToken cancellation, TransferLane? lane = null)
    {
        lock (_stateGate)
        {
            if (_disposed) return;
            _users++;
        }
        try { await ReadDataStreamAsync(stream, lane, cancellation).ConfigureAwait(false); }
        finally { Release(); }
    }

    private async Task ReadDataStreamAsync(Stream stream, TransferLane? lane, CancellationToken cancellation)
    {
        // Oturum bitince (ör. yerini yeni bağlantıya bıraktıysa) ölü soketteki okuma da bırakılsın.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _abort.Token);
        CancellationToken ct = linked.Token;
        byte[] header = new byte[DataFraming.HeaderSize];

        while (true)
        {
            // Başarısız oturumda soketi hemen kapatma: gönderen, veri akışının kopmasını kontrol
            // kanalındaki iptal/hata mesajından önce görürse nedeni bilmeden yeniden bağlanır.
            // Başarıda ise okumaya devam: bitiş işaretini henüz yollamamış akışlar hataya düşmesin.
            if (_outcome.Task is { IsCompleted: true, Result: not null })
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);

            try
            {
                await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
            }
            catch (EndOfStreamException)
            {
                return; // gönderen akışı kapattı
            }

            lane?.AddBytes(header.Length);
            (int fileId, long offset, int length, ulong hash) = DataFraming.ReadHeader(header);

            if (fileId == ProtocolConstants.EndOfStreamFileId)
            {
                OnSentinel();
                continue;
            }

            // Taşmasız sınır kontrolü: offset + length yerine offset > Size - length kullan.
            if (!_slots.TryGetValue(fileId, out FileSlot? slot) ||
                length <= 0 || length > ProtocolConstants.ChunkSize ||
                offset < 0 || offset % ProtocolConstants.ChunkSize != 0 ||
                offset > slot!.Entry.Size - length)
            {
                throw new InvalidDataException($"Geçersiz parça başlığı (fileId={fileId}, offset={offset}, len={length}).");
            }

            byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
            try
            {
                for (int read = 0; read < length; read += DataFraming.SliceSize)
                {
                    int slice = Math.Min(DataFraming.SliceSize, length - read);
                    await stream.ReadExactlyAsync(buffer.AsMemory(read, slice), ct).ConfigureAwait(false);
                    lane?.AddBytes(slice);
                }

                if (DataFraming.Hash(buffer.AsSpan(0, length)) != hash)
                {
                    // TLS altında pratikte olmaz; disk/bellek hatasına karşı emniyet.
                    QueueResend(new ChunkRef(fileId, offset, length));
                    continue;
                }

                try { WriteChunk(slot, offset, buffer.AsSpan(0, length), hash); }
                catch (Exception ex) { Fail($"Dosya yazılamadı ({slot.Entry.RelativePath}): {ex.Message}", local: true); }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    private void WriteChunk(FileSlot slot, long offset, ReadOnlySpan<byte> payload, ulong hash)
    {
        int chunkIndex = (int)(offset / ProtocolConstants.ChunkSize);

        lock (slot.Gate)
        {
            if (slot.Done.ContainsKey(chunkIndex) || !slot.Writing.Add(chunkIndex)) return; // elimizdeki parça yeniden geldi
        }

        SafeFileHandle handle = EnsureHandle(slot);
        RandomAccess.Write(handle, payload, offset);

        bool fileCompleted = false;
        lock (slot.Gate)
        {
            slot.Writing.Remove(chunkIndex);
            slot.Done.Add(chunkIndex, hash);
            if (!slot.Counted && slot.Done.Count == slot.TotalChunks)
            {
                slot.Counted = true;
                fileCompleted = true;
            }
        }

        Handle.AddBytes(payload.Length);

        if (fileCompleted)
        {
            CloseSlotHandle(slot);
            if (Interlocked.Decrement(ref _remainingFiles) == 0)
                FinalizeSuccess();
        }
    }

    private SafeFileHandle EnsureHandle(FileSlot slot)
    {
        if (slot.Handle is { } existing) return existing;
        lock (slot.Gate)
        {
            if (slot.Handle is { } h) return h;
            Directory.CreateDirectory(Path.GetDirectoryName(slot.LocalPath)!);
            // OpenOrCreate: resume'da mevcut kısmî dosya korunur. Ön tahsis parçalanmayı azaltır.
            SafeFileHandle handle = File.OpenHandle(slot.LocalPath, FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, FileOptions.None);
            try
            {
                if (RandomAccess.GetLength(handle) != slot.Entry.Size)
                    RandomAccess.SetLength(handle, slot.Entry.Size);
            }
            catch
            {
                handle.Dispose(); // disk dolu: dosya kilitli kalıp sonraki denemeyi engellemesin
                throw;
            }
            slot.Stamp = null;
            slot.Handle = handle;
            return handle;
        }
    }

    private void CloseSlotHandle(FileSlot slot)
    {
        lock (slot.Gate)
        {
            if (slot.Handle is null) return;
            try { slot.Stamp = new FileStamp(slot.Entry.Size, File.GetLastWriteTimeUtc(slot.Handle).Ticks); }
            catch (Exception) { } // damgasız kalan dosya devamda hash'iyle doğrulanır
            slot.Handle.Dispose();
            slot.Handle = null;
        }
    }

    private void OnSentinel()
    {
        if (Interlocked.Increment(ref _sentinelsSeen) < Volatile.Read(ref _expectedSentinels))
            return;

        // Dalga bitti: gönderen elindekileri yolladı. Eksik kaldıysa yeniden iste.
        if (_outcome.Task.IsCompleted)
            return;

        List<ChunkRef> missing = ComputeMissingChunks();
        if (missing.Count == 0)
        {
            // Tamamlanma normalde son parçayla tetiklenir; sıfır dosyalı/boş transferlerde buradan.
            FinalizeSuccess();
            return;
        }

        // Sonraki dalga tek akıştan gelir ve tek sentinel ile biter.
        Volatile.Write(ref _expectedSentinels, 1);
        Interlocked.Exchange(ref _sentinelsSeen, 0);

        lock (_resendGate)
        {
            missing.AddRange(_pendingResend);
            _pendingResend.Clear();
            missing = missing.Distinct().ToList();
            _unansweredResend = missing;
        }
        ResendNeeded?.Invoke(missing);
    }

    private void QueueResend(ChunkRef chunk)
    {
        lock (_resendGate) _pendingResend.Add(chunk);
    }

    private List<ChunkRef> ComputeMissingChunks()
    {
        var missing = new List<ChunkRef>();
        foreach (FileSlot slot in _slots.Values)
        {
            if (slot.TotalChunks == 0) continue;
            lock (slot.Gate)
            {
                if (slot.Done.Count == slot.TotalChunks) continue;
                for (int i = 0; i < slot.TotalChunks; i++)
                {
                    if (!slot.Done.ContainsKey(i))
                        missing.Add(new ChunkRef(slot.Entry.Id,
                            (long)i * ProtocolConstants.ChunkSize,
                            (int)ChunkLength(slot.Entry.Size, i)));
                }
            }
        }
        return missing;
    }

    private void FinalizeSuccess()
    {
        // Tek girişli: son parça ile OnSentinel aynı anda tetikleyebilir; yalnızca ilki çalışsın.
        if (Interlocked.Exchange(ref _finalized, 1) != 0)
            return;

        try
        {
            foreach (string dir in _offer.EmptyDirectories)
                Directory.CreateDirectory(FileTreeScanner.ResolveDestinationPath(DestinationRoot, MapPath(dir)));

            // Sıfır boyutlu dosyaları oluştur.
            foreach (FileSlot slot in _slots.Values.Where(s => s.Entry.Size == 0))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(slot.LocalPath)!);
                if (!File.Exists(slot.LocalPath))
                    File.WriteAllBytes(slot.LocalPath, []);
            }

            lock (_stateGate)
            {
                if (_outcome.Task.IsCompleted) return; // son anda iptal edildi: kayıt kalsın
                PartialState.Delete(PartialPath);
                _outcome.TrySetResult(null);
            }
        }
        catch (Exception ex)
        {
            Fail($"Tamamlama hatası: {ex.Message}", local: true);
        }
    }

    /// <param name="autoResume">false: kullanıcı iptal etti, bir sonraki gönderimde yeniden sorulsun.</param>
    /// <param name="local">true: hata bu cihazda, gönderen yeniden denemesin.</param>
    public void Fail(string reason, bool autoResume = true, bool local = false)
    {
        lock (_stateGate)
        {
            if (!_outcome.Task.IsCompleted) IsLocalFailure = local;
            SavePartial(autoResume);
            _outcome.TrySetResult(reason);
        }
    }

    /// <summary>
    /// Resume için mevcut durumu diske yazar (periyodik ve iptal/hata anında). Kilit: eşzamanlı iki
    /// kayıt aynı geçici dosyada çakışıp iptal kararını yutmasın, biten transferin kaydı geri gelmesin.
    /// </summary>
    public void SavePartial(bool autoResume = true)
    {
        lock (_stateGate)
        {
            // İptal kararı kalıcı: sonraki periyodik kayıt onu "sormadan devam"a çevirmesin.
            _autoResume &= autoResume;
            // Başarıyla biten oturum partial dosyayı silmiştir; yarış sonucu yeniden yazma.
            if (_outcome.Task is { IsCompleted: true, Result: null })
                return;
            WritePartial();
        }
    }

    private void WritePartial()
    {
        try
        {
            var state = new PartialState
            {
                Signature = _signature,
                SenderFingerprint = SenderFingerprint,
                DestinationRoot = DestinationRoot,
                AutoResume = _autoResume,
                RootRenames = _rootRenames,
            };
            foreach (FileSlot slot in _slots.Values)
            {
                lock (slot.Gate)
                {
                    if (slot.Done.Count == 0) continue;
                    state.CompletedChunkHashesByPath[slot.Entry.RelativePath] = new Dictionary<int, ulong>(slot.Done);
                    if (slot.Stamp is { } stamp)
                        state.Stamps[slot.Entry.RelativePath] = stamp;
                }
            }
            state.Save(PartialPath);
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        lock (_stateGate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _abort.Cancel();
        Release();
    }

    /// <summary>
    /// Son kullanıcı çıkınca dosyaları kapatır. Yazması süren bir akış varken "kapandı" denirse aynı
    /// hedefe devam eden yeni oturum dosyayı kilitli bulur.
    /// </summary>
    private void Release()
    {
        lock (_stateGate)
        {
            if (--_users > 0) return;
        }
        foreach (FileSlot slot in _slots.Values)
            CloseSlotHandle(slot);
        // Damga dosya kapanırken alınır: açık olan dosyanın parçaları ancak bu son kayıtla, devamda
        // baştan okunmadan sürer.
        if (_outcome.Task.IsCompleted)
            SavePartial();
        lock (ReservedRoots) ReservedRoots.ExceptWith(_reservedRoots);
        _closed.TrySetResult();
    }
}
