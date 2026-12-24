namespace Behind.Tests.Helpers;

internal sealed class PausingReadStream(byte[] content) : MemoryStream(content)
{
    private readonly TaskCompletionSource _readStarted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _allowRead =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task ReadStarted => _readStarted.Task;

    public void ContinueReading() => _allowRead.TrySetResult();

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        _readStarted.TrySetResult();
        await _allowRead.Task.WaitAsync(cancellationToken);
        return await base.ReadAsync(buffer, cancellationToken);
    }
}
