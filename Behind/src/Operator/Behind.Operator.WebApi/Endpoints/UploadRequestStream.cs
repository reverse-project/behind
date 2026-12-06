using Behind.Common.Storage;

namespace Behind.Operator.WebApi.Endpoints;

internal sealed class UploadRequestStream(Stream source, long maximum) : Stream
{
    private long _read;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, (int)Math.Min(count, maximum - _read + 1));
        _read += read;
        if (_read > maximum)
        {
            throw new ContentSizeLimitExceededException();
        }
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await source.ReadAsync(buffer[..(int)Math.Min(buffer.Length, maximum - _read + 1)], cancellationToken);
        _read += read;
        if (_read > maximum)
        {
            throw new ContentSizeLimitExceededException();
        }
        return read;
    }
}
