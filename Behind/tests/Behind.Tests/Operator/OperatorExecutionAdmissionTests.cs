using Behind.Operator.Domain;

namespace Behind.Tests.Operator;

public sealed class OperatorInProcessExecutionDrainTests
{
    [Fact]
    public async Task CloseRejectsNewWorkAndDrainsAllAdmittedWork()
    {
        var admission = new OperatorInProcessExecutionDrain();
        var first = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRun = admission.TryTrack(() => first.Task).Match(
            () => throw new InvalidOperationException(), value => value);
        var secondRun = admission.TryTrack(() => second.Task).Match(
            () => throw new InvalidOperationException(), value => value);

        var drain = admission.CloseAndDrainAsync();
        var called = false;
        var rejected = admission.TryTrack(() =>
        {
            called = true;
            return Task.FromResult(3);
        });
        Assert.True(rejected.IsNone());
        Assert.False(called);
        Assert.False(drain.IsCompleted);

        first.SetResult(1);
        Assert.Equal(1, await firstRun);
        Assert.False(drain.IsCompleted);
        second.SetResult(2);
        Assert.Equal(2, await secondRun);
        await drain;
        await admission.CloseAndDrainAsync();
    }

    [Fact]
    public async Task ExceptionsAndCancellationStillReleaseAdmittedWork()
    {
        var admission = new OperatorInProcessExecutionDrain();
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = admission.TryTrack(() => completion.Task).Match(
            () => throw new InvalidOperationException(), value => value);
        var failed = admission.TryTrack<int>(() => throw new InvalidOperationException()).Match(
            () => throw new InvalidOperationException(), value => value);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failed);

        var drain = admission.CloseAndDrainAsync();
        Assert.False(drain.IsCompleted);
        completion.SetCanceled();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        await drain;
    }

    [Fact]
    public async Task CancellingDrainDoesNotReopenAdmissionOrForgetActiveWork()
    {
        var admission = new OperatorInProcessExecutionDrain();
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = admission.TryTrack(() => completion.Task).Match(
            () => throw new InvalidOperationException(), value => value);
        using var cancellation = new CancellationTokenSource();

        var interruptedDrain = admission.CloseAndDrainAsync(cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interruptedDrain);
        Assert.True(admission.TryTrack(() => Task.FromResult(1)).IsNone());
        var drain = admission.CloseAndDrainAsync();
        Assert.False(drain.IsCompleted);
        completion.SetResult(1);
        await run;
        await drain;
    }

    [Fact]
    public async Task ClosingRacesWithAdmissionsWithoutLosingAcceptedWork()
    {
        var admission = new OperatorInProcessExecutionDrain();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenders = Enumerable.Range(0, 100).Select(async _ =>
        {
            await start.Task;
            return admission.TryTrack(() => release.Task);
        }).ToArray();

        start.SetResult();
        var drain = admission.CloseAndDrainAsync();
        var accepted = (await Task.WhenAll(contenders))
            .Select(result => result.Match(() => Task.FromResult(false), async task =>
            {
                await task;
                return true;
            })).ToArray();
        if (accepted.Any(task => !task.IsCompleted))
        {
            Assert.False(drain.IsCompleted);
        }
        release.SetResult(1);
        await Task.WhenAll(accepted);
        await drain;
        Assert.True(admission.TryTrack(() => Task.FromResult(1)).IsNone());
    }

    [Fact]
    public async Task CallbackCanCloseAdmissionSynchronously()
    {
        var admission = new OperatorInProcessExecutionDrain();
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task drain = Task.CompletedTask;
        var run = admission.TryTrack(() =>
        {
            drain = admission.CloseAndDrainAsync();
            return completion.Task;
        }).Match(() => throw new InvalidOperationException(), value => value);

        Assert.False(drain.IsCompleted);
        completion.SetResult(1);
        Assert.Equal(1, await run);
        await drain;
    }
}
