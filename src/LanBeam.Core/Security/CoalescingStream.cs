namespace LanBeam.Core.Security;

/// <summary>
/// SslStream her 16 KB'lık TLS kaydı için ayrı bir soket çağrısı yapar. Bu ara akış yazılan kayıtları
/// Flush'a kadar biriktirir, okurken de tek çağrıda büyük blok alır.
/// </summary>
/// <remarks>
/// Bir okuyucu ve bir yazıcı aynı anda çalışabilir. Yazma ayrıca kilitlidir: TLS anahtar yenilemesinde
/// SslStream okuma tarafından da yazar.
/// </remarks>
internal sealed class CoalescingStream(Stream inner) : Stream
{
    private const int BufferSize = 256 * 1024;
    private readonly byte[] _write = GC.AllocateUninitializedArray<byte>(BufferSize);
    private readonly byte[] _read = GC.AllocateUninitializedArray<byte>(BufferSize);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private int _writeCount, _readPos, _readCount;

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_writeCount + data.Length > BufferSize) await SendBufferedAsync(ct).ConfigureAwait(false);
            if (data.Length > BufferSize)
            {
                await inner.WriteAsync(data, ct).ConfigureAwait(false);
                return;
            }
            data.CopyTo(_write.AsMemory(_writeCount));
            _writeCount += data.Length;
        }
        finally { _writeGate.Release(); }
    }

    private async ValueTask SendBufferedAsync(CancellationToken ct)
    {
        int count = _writeCount;
        _writeCount = 0;
        if (count > 0) await inner.WriteAsync(_write.AsMemory(0, count), ct).ConfigureAwait(false);
    }

    public override async Task FlushAsync(CancellationToken ct)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try { await SendBufferedAsync(ct).ConfigureAwait(false); }
        finally { _writeGate.Release(); }
        await inner.FlushAsync(ct).ConfigureAwait(false);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> target, CancellationToken ct = default)
    {
        if (target.Length == 0) return 0;
        if (_readPos == _readCount)
        {
            _readPos = _readCount = 0; // okuma iptal edilirse eldeki eski veri yeni sanılmasın
            _readCount = await inner.ReadAsync(_read, ct).ConfigureAwait(false);
            if (_readCount == 0) return 0;
        }
        int count = Math.Min(target.Length, _readCount - _readPos);
        _read.AsMemory(_readPos, count).CopyTo(target);
        _readPos += count;
        return count;
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    // SslStream eşzamanlı yazmayı yalnız kapanış uyarısı için kullanır ve ardından Flush çağırmaz.
    public override void Write(byte[] buffer, int offset, int count)
    {
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        Flush();
    }
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override void Flush() => FlushAsync(CancellationToken.None).GetAwaiter().GetResult();

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}
