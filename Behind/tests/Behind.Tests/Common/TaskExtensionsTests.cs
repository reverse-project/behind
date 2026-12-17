namespace Behind.Tests.Common;

public class TaskExtensionsTests
{
    [Fact]
    public async Task Map_TransformsCompletedTaskAndCompletedTaskWithoutValue()
    {
        Assert.Equal(10, await Task.FromResult(5).Map(value => value * 2));
        Assert.Equal(11, await Task.CompletedTask.Map(() => 11));
    }

    [Fact]
    public async Task Apply_ComposesTaskFunctionsAndArguments()
    {
        var add = Task.FromResult<Func<int, int, int>>((left, right) => left + right);

        Assert.Equal(7, await add.Apply(Task.FromResult(3)).Apply(Task.FromResult(4)));
        Assert.Equal(12, await Task.FromResult<Func<int, int>>(value => value * 3).Apply(Task.FromResult(4)));
    }

    [Fact]
    public async Task MapFaulted_HandlesSuccessAndFailure()
    {
        var success = Task.FromResult(4).Map(
            _ => -1,
            value => value * 2);
        var failure = Task.FromException<int>(new InvalidOperationException()).Map(
            _ => -1,
            value => value * 2);

        Assert.Equal(8, await success);
        Assert.Equal(-1, await failure);
    }

    [Fact]
    public async Task Bind_LinqAndForEach_ExerciseSuccessfulPaths()
    {
        var bound = await Task.FromResult(3).Bind(value => Task.FromResult(value + 2));
        var selected = await (from value in Task.FromResult(3)
                              from nested in Task.FromResult(value * 2)
                              select nested);
        var count = 0;
        await Task.FromResult(5).ForEach(value => count = value);

        Assert.Equal(5, bound);
        Assert.Equal(6, selected);
        Assert.Equal(5, count);
    }

    [Fact]
    public async Task RecoverAndRecoverWith_HandleFaultedAndSuccessfulTasks()
    {
        var recovered = await Task.FromException<int>(new InvalidOperationException())
            .Recover(_ => 8);
        var recoveredWith = await Task.FromException<int>(new InvalidOperationException())
            .RecoverWith(_ => Task.FromResult(9));
        var unchanged = await Task.FromResult(6).Recover(_ => 8);
        var unchangedWith = await Task.FromResult(7).RecoverWith(_ => Task.FromResult(9));

        Assert.Equal(8, recovered);
        Assert.Equal(9, recoveredWith);
        Assert.Equal(6, unchanged);
        Assert.Equal(7, unchangedWith);
    }

    [Fact]
    public async Task OrElse_UsesFallbackOnlyForFaultedTasks()
    {
        var recovered = await Task.FromException<int>(new InvalidOperationException())
            .OrElse(() => Task.FromResult(10));
        var unchanged = await Task.FromResult(11)
            .OrElse(() => Task.FromResult(12));

        Assert.Equal(10, recovered);
        Assert.Equal(11, unchanged);
    }

    [Fact]
    public async Task WhereAndJoin_ExerciseAcceptedAndRejectedValues()
    {
        Assert.Equal(4, await Task.FromResult(4).Where(value => value > 2));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Task.FromResult(1).Where(value => value > 2));

        Assert.Equal(6, await Task.FromResult(3).Join(
            Task.FromResult(3),
            value => value,
            value => value,
            (left, right) => left + right));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Task.FromResult(3).Join(
                Task.FromResult(4),
                value => value,
                value => value,
                (left, right) => left + right));
    }

    [Fact]
    public async Task GroupJoin_ProjectsInnerMatches()
    {
        var result = await Task.FromResult(5).GroupJoin(
            Task.FromResult(5),
            outer => outer,
            inner => inner,
            (outer, innerTask) => outer + innerTask.GetAwaiter().GetResult());

        Assert.Equal(10, result);
    }

    [Fact]
    public async Task TaskExtensions_AdditionalCurriedMapApplyAndNoValueBranches()
    {
        var ternary = Task.FromResult((int a, int b, int c) => a + b + c);
        Assert.Equal(6, await ternary.Apply(Task.FromResult(1)).Apply(Task.FromResult(2)).Apply(Task.FromResult(3)));

        Assert.Equal(14, await Task.CompletedTask.Map(() => 14));
        Assert.Equal(15, await Task.CompletedTask.SelectMany(
            _ => Task.FromResult(15),
            (_, value) => value));
    }

    [Fact]
    public async Task FaultedTasks_PropagateThroughAsyncExtensions()
    {
        var source = Task.FromException<int>(new InvalidOperationException("source"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => source.Map(value => value * 2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.Bind(value => Task.FromResult(value)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Task.FromResult<Func<int, int>>(value => value * 2).Apply(source));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.CompletedTask.Map<int>(
            () => throw new InvalidOperationException()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.SelectMany(
            value => Task.FromResult(value),
            (_, value) => value));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.FromException(new InvalidOperationException())
            .SelectMany(_ => Task.FromResult(1), (_, value) => value));
    }

    [Fact]
    public async Task Continuations_OnlyRunForSuccessfulTasksAndGroupJoinFiltersNonMatches()
    {
        var faulted = Task.FromException<int>(new InvalidOperationException("already observed"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => faulted);

        var continued = false;
        var continuation = faulted.ForEach(_ => continued = true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => continuation);
        Assert.False(continued);

        var inner = await Task.FromResult(5).GroupJoin(
            Task.FromResult(4),
            outer => outer,
            item => item,
            (_, matchingTask) => matchingTask);
        await Assert.ThrowsAsync<OperationCanceledException>(() => inner);
    }

    [Fact]
    public async Task TaskApply_CoversThreeThroughNineArgumentFunctions()
    {
        var three = Task.FromResult<Func<int, int, int, int>>((a, b, c) => a + b + c);
        var four = Task.FromResult<Func<int, int, int, int, int>>((a, b, c, d) => a + b + c + d);
        var five = Task.FromResult<Func<int, int, int, int, int, int>>((a, b, c, d, e) => a + b + c + d + e);
        var six = Task.FromResult<Func<int, int, int, int, int, int, int>>((a, b, c, d, e, f) => a + b + c + d + e + f);
        var seven = Task.FromResult<Func<int, int, int, int, int, int, int, int>>((a, b, c, d, e, f, g) => a + b + c + d + e + f + g);
        var eight = Task.FromResult<Func<int, int, int, int, int, int, int, int, int>>((a, b, c, d, e, f, g, h) => a + b + c + d + e + f + g + h);
        var nine = Task.FromResult<Func<int, int, int, int, int, int, int, int, int, int>>((a, b, c, d, e, f, g, h, i) => a + b + c + d + e + f + g + h + i);

        Assert.Equal(6, await three.Apply(Task.FromResult(1)).Apply(Task.FromResult(2)).Apply(Task.FromResult(3)));
        Assert.Equal(10, await four.Apply(Task.FromResult(1)).Apply(Task.FromResult(2)).Apply(Task.FromResult(3)).Apply(Task.FromResult(4)));
        Assert.Equal(15, await five.Apply(Task.FromResult(1)).Apply(Task.FromResult(2)).Apply(Task.FromResult(3)).Apply(Task.FromResult(4)).Apply(Task.FromResult(5)));
        Assert.Equal(21, await six.Apply(Task.FromResult(1)).Apply(Task.FromResult(2)).Apply(Task.FromResult(3)).Apply(Task.FromResult(4)).Apply(Task.FromResult(5)).Apply(Task.FromResult(6)));
        Assert.Equal(28, await seven.Apply(Task.FromResult(1)).Apply(Task.FromResult(2)).Apply(Task.FromResult(3)).Apply(Task.FromResult(4)).Apply(Task.FromResult(5)).Apply(Task.FromResult(6)).Apply(Task.FromResult(7)));
        Assert.Equal(36, await eight.Apply(Task.FromResult(1)).Apply(Task.FromResult(2)).Apply(Task.FromResult(3)).Apply(Task.FromResult(4)).Apply(Task.FromResult(5)).Apply(Task.FromResult(6)).Apply(Task.FromResult(7)).Apply(Task.FromResult(8)));
        Assert.Equal(45, await nine.Apply(Task.FromResult(1)).Apply(Task.FromResult(2)).Apply(Task.FromResult(3)).Apply(Task.FromResult(4)).Apply(Task.FromResult(5)).Apply(Task.FromResult(6)).Apply(Task.FromResult(7)).Apply(Task.FromResult(8)).Apply(Task.FromResult(9)));
    }

    [Fact]
    public async Task ContinuationOperators_UseFaultHandlerAndDoNotContinueCanceledTasks()
    {
        var mapped = await Task.FromException<int>(new InvalidOperationException("mapped"))
            .Map(exception => exception.InnerException!.Message, value => value.ToString());
        Assert.Equal("mapped", mapped);

        var canceled = Task.FromCanceled<int>(new CancellationToken(canceled: true));
        var ran = false;
        var continuation = canceled.ForEach(_ => ran = true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => continuation);
        Assert.False(ran);
    }
}
