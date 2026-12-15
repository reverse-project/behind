namespace Behind.Tests.Common;

public class FunctionalExtensionsTests
{
    [Fact]
    public void ConsFunctionPrependsToEmptyAndNonemptySequences()
    {
        var prepend = FunctionalExtensions.Cons<int>();
        Assert.Equal([1], prepend(1, []));
        Assert.Equal([1, 2, 3], prepend(1, [2, 3]));
        Assert.Equal([4, 5], FunctionalExtensions.Cons<int>()(4, [5]));
    }

    [Fact]
    public void GetDifferences_ReportsNullTransitionsAndIgnoresWriteOnlyProperties()
    {
        var before = new NullableDifferenceSample { Name = null, Count = 3 };
        var after = new NullableDifferenceSample { Name = "new", Count = 3 };

        var added = Assert.Single(before.GetDifferences(after));
        Assert.Equal(nameof(NullableDifferenceSample.Name), added.PropertyName);
        Assert.Null(added.OldValue);
        Assert.Equal("new", added.NewValue);
        var removed = Assert.Single(after.GetDifferences(before));
        Assert.Equal("new", removed.OldValue);
        Assert.Null(removed.NewValue);
    }

    [Fact]
    public void Using_FactoryFailureDoesNotInvokeCallbackAndPropagatesOriginalException()
    {
        var failure = new InvalidOperationException("factory failed");
        var invoked = false;

        var actual = Assert.Throws<InvalidOperationException>(() => FunctionalExtensions.Using(
            () => throw failure, (DisposableProbe _) => { invoked = true; }));

        Assert.Same(failure, actual);
        Assert.False(invoked);
    }

    private sealed class NullableDifferenceSample
    {
        public string? Name { get; set; }
        public int Count { get; set; }
        public string WriteOnly { set { } }
    }


    [Fact]
    public void Curry_TwoArgFunc_ReturnsCorrectResult()
    {
        Func<int, int, int> add = (a, b) => a + b;
        Func<int, Func<int, int>> c = add.Curry();
        Assert.Equal(5, c(2)(3));
    }

    [Fact]
    public void Curry_TwoArgFunc_IsPartiallyApplicable()
    {
        Func<int, int, int> multiply = (a, b) => a * b;
        var times3 = multiply.Curry()(3);
        Assert.Equal(12, times3(4));
        Assert.Equal(15, times3(5));
    }



    [Fact]
    public void CurryFirst_ThreeArgFunc_CurriesFirstArgOnly()
    {
        Func<int, int, int, int> add3 = (a, b, c) => a + b + c;
        Func<int, Func<int, int, int>> c = add3.CurryFirst();
        Assert.Equal(6, c(1)(2, 3));
    }

    [Fact]
    public void CurryFirst_ThreeArgFunc_RemainingArgsWorkCorrectly()
    {
        Func<int, int, int, int> sub = (a, b, c) => a - b - c;
        var from10 = sub.CurryFirst()(10);
        Assert.Equal(3, from10(5, 2));
    }



    [Fact]
    public void Tap_ReturnsOriginalValue()
    {
        var tap = Tap<int>(x => { });
        var result = tap(42);
        Assert.Equal(42, result);
    }

    [Fact]
    public void Tap_RunsAction()
    {
        int captured = 0;
        var tap = Tap<int>(x => captured = x);
        tap(99);
        Assert.Equal(99, captured);
    }



    [Fact]
    public void Pipe_WithFunc_AppliesFunction()
    {
        var result = 5.Pipe(x => x * 2);
        Assert.Equal(10, result);
    }

    [Fact]
    public void Pipe_WithFunc_ChainsTransformations()
    {
        var result = 3.Pipe(x => x + 1).Pipe(x => x * 10);
        Assert.Equal(40, result);
    }



    [Fact]
    public void Pipe_WithAction_ReturnsOriginalValue()
    {
        var result = 7.Pipe(x => { _ = x; });
        Assert.Equal(7, result);
    }

    [Fact]
    public void Pipe_WithAction_RunsAction()
    {
        int captured = 0;
        5.Pipe(x => captured = x);
        Assert.Equal(5, captured);
    }



    [Fact]
    public void List_WithItems_CreatesEnumerable()
    {
        var list = List(1, 2, 3);
        Assert.Equal(3, list.Count());
    }

    [Fact]
    public void List_WithItems_ContainsAllItems()
    {
        var list = List("a", "b", "c");
        Assert.Contains("a", list);
        Assert.Contains("b", list);
        Assert.Contains("c", list);
    }

    [Fact]
    public void List_Empty_ReturnsEmptyEnumerable()
    {
        var list = List<int>();
        Assert.Empty(list);
    }



    [Fact]
    public void Pair_StoresKey()
    {
        var pair = Pair("myKey", 42);
        Assert.Equal("myKey", pair.Key);
    }

    [Fact]
    public void Pair_StoresValue()
    {
        var pair = Pair("myKey", 42);
        Assert.Equal(42, pair.Value);
    }



    [Fact]
    public void Unit_ReturnsDefaultValueTuple()
    {
        var unit = Unit();
        Assert.Equal(default(ValueTuple), unit);
    }

    [Fact]
    public void ReferenceOptions_ExerciseNullAndNotNullBranches()
    {
        string? value = "present";
        string? missing = null;
        var nullCalls = 0;
        var valueCalls = 0;

        missing.Null(() => nullCalls++);
        missing.NotNull(text => valueCalls++, () => nullCalls++);
        value.Null(() => nullCalls++, text => valueCalls++);
        value.NotNull(text => valueCalls++);

        Assert.Equal(2, nullCalls);
        Assert.Equal(2, valueCalls);
    }

    [Fact]
    public void NullableValueOptions_ExerciseHasValueBranches()
    {
        int? value = 12;
        int? missing = null;
        var nullCalls = 0;
        var valueCalls = 0;

        missing.ToOption().Match(() => nullCalls++, _ => valueCalls++);
        value.ToOption().Match(() => nullCalls++, _ => valueCalls++);
        missing.Null(() => nullCalls++, number => valueCalls++);
        missing.NotNull(number => valueCalls++, () => nullCalls++);
        value.Null(() => nullCalls++, number => valueCalls++);
        value.NotNull(number => valueCalls++);

        Assert.Equal(3, nullCalls);
        Assert.Equal(3, valueCalls);
    }

    [Fact]
    public void AreEqual_HandlesReferencesAndNulls()
    {
        var reference = new[] { 1, 2 };

        Assert.True(reference.AreEqual(reference));
        Assert.False(((object?)null).AreEqual(reference));
        Assert.False(reference.AreEqual(null));
        Assert.False(new[] { 1, 2 }.AreEqual(new[] { 1, 3 }));
    }

    [Fact]
    public void GetDifferences_ReportsOnlyChangedPublicProperties()
    {
        var original = new DifferenceSample("a", 1);
        var same = new DifferenceSample("a", 1);
        var changed = new DifferenceSample("b", 2);

        Assert.Empty(original.GetDifferences(same));
        Assert.Equal(2, original.GetDifferences(changed).Count);
    }

    [Fact]
    public void Range_EnumeratesForwardAndBackwardBounds()
    {
        Assert.Equal([0, 1, 2], FunctionalExtensions.Range(0, 2));
        Assert.Equal(['a', 'b'], FunctionalExtensions.Range('a', 'b'));
        Assert.Empty(FunctionalExtensions.Range(3, 1));
    }

    [Fact]
    public void TryFinally_InvokesActionForCompletedAndFailedOperations()
    {
        var completedCalls = 0;
        var failedCalls = 0;

        Exceptional<int> completed = 5;
        Exceptional<int> failed = new InvalidOperationException();
        completed.Match(_ => completedCalls++, value => completedCalls++);
        failed.Match(_ => failedCalls++, value => completedCalls++);

        Assert.Equal(1, completedCalls);
        Assert.Equal(1, failedCalls);
    }

    [Fact]
    public async Task TryAsync_HandlesSuccessAndFailure()
    {
        var success = await FunctionalExtensions.TryAsync(() => Task.FromResult(9));
        var failure = await FunctionalExtensions.TryAsync<int>(() => Task.FromException<int>(new InvalidOperationException()));

        Assert.Equal(9, success.Match(_ => -1, value => value));
        Assert.True(failure.Match(_ => true, _ => false));
    }

    [Fact]
    public void CollectionHelpers_PreserveAndCombineValues()
    {
        Assert.Equal(["a"], "a".Cons(Array.Empty<string>()));
        Assert.Equal(["a", "b"], "a".Cons(["b"]));
        Assert.Equal(["x"], FunctionalExtensions.SingletonList<string>()("x"));
    }

    [Fact]
    public void Using_DisposesCreatedAndSuppliedResources()
    {
        var first = new DisposableProbe();
        var second = new DisposableProbe();

        Assert.Equal(11, FunctionalExtensions.Using(first, probe => 11));
        Assert.False(second.IsDisposed);
        FunctionalExtensions.Using(() => second, probe => { probe.Mark(); });

        Assert.True(first.IsDisposed);
        Assert.True(second.IsDisposed);
    }

    [Fact]
    public void NullCallbacks_OptionalBranchesCanBeOmitted()
    {
        string? text = "value";
        string? missingText = null;
        int? number = 0;
        int? missingNumber = null;
        var calls = 0;

        text.Null(() => calls++);
        missingText.NotNull(_ => calls++);
        number.Null(() => calls++);
        missingNumber.NotNull(_ => calls++);

        Assert.Equal(0, calls);
        Assert.Equal(Some("value"), text.ToOption());
        Assert.True(missingText.ToOption().IsNone());
        Assert.Equal(Some(0), number.ToOption());
        Assert.True(missingNumber.ToOption().IsNone());
    }

    [Fact]
    public void AreEqual_UsesValueEqualityForDistinctReferences()
    {
        object first = new string(['a', 'b']);
        object second = new string(['a', 'b']);
        object? missing = null;

        Assert.NotSame(first, second);
        Assert.True(first.AreEqual(second));
        Assert.True(missing.AreEqual(null));
        Assert.False(first.AreEqual(null));
        Assert.False(missing.AreEqual(first));
    }

    [Fact]
    public void Using_DisposesResourceWhenCallbackThrows()
    {
        var supplied = new DisposableProbe();
        var created = new DisposableProbe();

        Assert.Throws<InvalidOperationException>(() =>
            FunctionalExtensions.Using(supplied, (Action<DisposableProbe>)(_ => throw new InvalidOperationException())));
        Assert.Throws<InvalidOperationException>(() =>
            FunctionalExtensions.Using(() => created, (Func<DisposableProbe, int>)(_ => throw new InvalidOperationException())));
        Assert.True(supplied.IsDisposed);
        Assert.True(created.IsDisposed);
    }

    private sealed record DifferenceSample(string Name, int Count);

    private sealed class DisposableProbe : IDisposable
    {
        public bool IsDisposed { get; private set; }
        public void Mark() { }
        public void Dispose() => IsDisposed = true;
    }
}



public class CommonExtensionsTests
{
    [Fact]
    public void GetTimestamp_UuidV7_ReturnsEmbeddedTimestamp()
    {
        var ms = 1_700_000_000_000L;
        var expected = DateTimeOffset.FromUnixTimeMilliseconds(ms);
        var guid = Guid.CreateVersion7(expected);

        var result = guid.GetTimestamp();

        Assert.InRange(result.ToUnixTimeMilliseconds(), ms - 1, ms + 1);
    }

    [Fact]
    public void GetTimestamp_DifferentTimestamp_ReturnsCorrectMs()
    {
        var ms = 1_000_000_000_000L;
        var expected = DateTimeOffset.FromUnixTimeMilliseconds(ms);
        var guid = Guid.CreateVersion7(expected);

        var result = guid.GetTimestamp();

        Assert.InRange(result.ToUnixTimeMilliseconds(), ms - 1, ms + 1);
    }

    [Fact]
    public void GetTimestamp_TwoGuidsCreatedAtDifferentTimes_ReturnsDifferentTimestamps()
    {
        var t1 = DateTimeOffset.FromUnixTimeMilliseconds(1_000_000_000_000L);
        var t2 = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L);

        var g1 = Guid.CreateVersion7(t1);
        var g2 = Guid.CreateVersion7(t2);

        Assert.NotEqual(g1.GetTimestamp(), g2.GetTimestamp());
    }
}
