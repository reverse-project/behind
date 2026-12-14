using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Behind.Common.Converters;

namespace Behind.Tests.Common;

public class OptionTests
{


    [Fact]
    public void Some_WrapsValue_IsSome()
    {
        var opt = Some(42);
        bool isSome = opt.Match(() => false, _ => true);
        Assert.True(isSome);
    }

    [Fact]
    public void None_IsNone()
    {
        Option<int> opt = None;
        bool isNone = opt.Match(() => true, _ => false);
        Assert.True(isNone);
    }

    [Fact]
    public void IsNone_ReportsWhetherTheOptionIsEmpty()
    {
        Option<int> none = None;

        Assert.True(none.IsNone());
        Assert.False(Some(1).IsNone());
    }

    [Fact]
    public void ImplicitFromValue_NonNull_IsSome()
    {
        Option<string> opt = "hello";
        bool isSome = opt.Match(() => false, _ => true);
        Assert.True(isSome);
    }

    [Fact]
    public void ImplicitFromNullReference_IsNone()
    {
        Option<string> opt = (string)(object)null!;
        bool isNone = opt.Match(() => true, _ => false);
        Assert.True(isNone);
    }



    [Fact]
    public void Match_Some_ReturnsSomeBranchResult()
    {
        var result = Some(10).Match(() => -1, v => v * 2);
        Assert.Equal(20, result);
    }

    [Fact]
    public void Match_None_ReturnsNoneBranchResult()
    {
        Option<int> opt = None;
        var result = opt.Match(() => -1, v => v * 2);
        Assert.Equal(-1, result);
    }



    [Fact]
    public void SomeEquality_SameValue_AreEqual()
    {
        Assert.Equal(Some(1), Some(1));
    }

    [Fact]
    public void SomeEquality_DifferentValues_AreNotEqual()
    {
        Assert.NotEqual(Some(1), Some(2));
    }

    [Fact]
    public void NoneEquality_TwoNones_AreEqual()
    {
        Option<int> a = None;
        Option<int> b = None;
        Assert.Equal(a, b);
    }

    [Fact]
    public void SomeVsNone_AreNotEqual()
    {
        Option<int> none = None;
        Assert.NotEqual(Some(1), none);
    }

    [Fact]
    public void EqualOperator_SameValue_ReturnsTrue()
    {
        Assert.True(Some("x") == Some("x"));
    }

    [Fact]
    public void NotEqualOperator_DifferentValues_ReturnsTrue()
    {
        Assert.True(Some("x") != Some("y"));
    }

    [Fact]
    public void NoneEqualsNone_ViaEqualsMethod()
    {
        Option<int> a = None;
        Assert.True(a.Equals(None));
    }



    [Fact]
    public void GetHashCode_SameValue_IsConsistent()
    {
        Assert.Equal(Some(5).GetHashCode(), Some(5).GetHashCode());
    }

    [Fact]
    public void GetHashCode_DifferentSomeValues_AreGenerallyDifferent()
    {

        Assert.NotEqual(Some(1).GetHashCode(), Some(999).GetHashCode());
    }



    [Fact]
    public void ToString_Some_ReturnsSomeFormat()
    {
        Assert.Equal("Some(5)", Some(5).ToString());
    }

    [Fact]
    public void ToString_None_ReturnsNone()
    {
        Option<int> opt = None;
        Assert.Equal("None", opt.ToString());
    }



    [Fact]
    public void AsEnumerable_Some_YieldsOneElement()
    {
        Assert.Single(Some(42).AsEnumerable());
    }

    [Fact]
    public void AsEnumerable_Some_YieldsCorrectValue()
    {
        Assert.Equal(42, Some(42).AsEnumerable().Single());
    }

    [Fact]
    public void AsEnumerable_None_YieldsNoElements()
    {
        Option<int> opt = None;
        Assert.Empty(opt.AsEnumerable());
    }



    [Fact]
    public void Map_Some_TransformsValue()
    {
        var result = Some(5).Map(x => x * 3);
        Assert.Equal(Some(15), result);
    }

    [Fact]
    public void Map_None_ReturnsNone()
    {
        Option<int> opt = None;
        var result = opt.Map(x => x * 3);
        Option<int> none = None;
        Assert.Equal(none, result);
    }



    [Fact]
    public void Bind_Some_ReturnsInnerOption()
    {
        var result = Some(5).Bind(x => x > 3 ? Some(x * 2) : (Option<int>)None);
        Assert.Equal(Some(10), result);
    }

    [Fact]
    public void Bind_Some_WhenFunctionReturnsNone_ReturnsNone()
    {
        var result = Some(1).Bind(x => x > 10 ? Some(x) : (Option<int>)None);
        Option<int> none = None;
        Assert.Equal(none, result);
    }

    [Fact]
    public void Bind_None_ReturnsNone()
    {
        Option<int> opt = None;
        var result = opt.Bind(x => Some(x * 2));
        Option<int> none = None;
        Assert.Equal(none, result);
    }



    [Fact]
    public void GetOrElse_Some_ReturnsValue()
    {
        Assert.Equal(5, Some(5).GetOrElse(0));
    }

    [Fact]
    public void GetOrElse_None_ReturnsDefault()
    {
        Option<int> opt = None;
        Assert.Equal(99, opt.GetOrElse(99));
    }

    [Fact]
    public void GetOrElse_WithFallbackFunc_Some_ReturnsValue()
    {
        Assert.Equal(5, Some(5).GetOrElse(() => 0));
    }

    [Fact]
    public void GetOrElse_WithFallbackFunc_None_CallsFallback()
    {
        Option<int> opt = None;
        Assert.Equal(7, opt.GetOrElse(() => 7));
    }



    [Fact]
    public void OrElse_Some_ReturnsLeft()
    {
        var result = Some(5).OrElse(Some(10));
        Assert.Equal(Some(5), result);
    }

    [Fact]
    public void OrElse_None_ReturnsRight()
    {
        Option<int> opt = None;
        var result = opt.OrElse(Some(10));
        Assert.Equal(Some(10), result);
    }

    [Fact]
    public void OrElse_WithFunc_Some_ReturnsLeft()
    {
        var result = Some(5).OrElse(() => Some(10));
        Assert.Equal(Some(5), result);
    }

    [Fact]
    public void OrElse_WithFunc_None_CallsFunc()
    {
        Option<int> opt = None;
        var result = opt.OrElse(() => Some(10));
        Assert.Equal(Some(10), result);
    }



    [Fact]
    public void Where_Some_PredicatePasses_ReturnsSome()
    {
        var result = Some(5).Where(x => x > 3);
        Assert.Equal(Some(5), result);
    }

    [Fact]
    public void Where_Some_PredicateFails_ReturnsNone()
    {
        var result = Some(1).Where(x => x > 10);
        Option<int> none = None;
        Assert.Equal(none, result);
    }

    [Fact]
    public void Where_None_ReturnsNone()
    {
        Option<int> opt = None;
        var result = opt.Where(x => x > 3);
        Option<int> none = None;
        Assert.Equal(none, result);
    }



    [Fact]
    public void Select_Some_TransformsValue()
    {
        var result = Some(5).Select(x => x.ToString());
        Assert.Equal(Some("5"), result);
    }

    [Fact]
    public void Select_None_ReturnsNone()
    {
        Option<int> opt = None;
        var result = opt.Select(x => x.ToString());
        Option<string> none = None;
        Assert.Equal(none, result);
    }

    [Fact]
    public void LinqQuery_Some_TransformsValue()
    {
        var result = from x in Some(4) select x * 2;
        Assert.Equal(Some(8), result);
    }



    [Fact]
    public void SelectMany_BothSome_ReturnsProjected()
    {
        var result = from x in Some(3)
                     from y in Some(4)
                     select x + y;
        Assert.Equal(Some(7), result);
    }

    [Fact]
    public void SelectMany_FirstNone_ReturnsNone()
    {
        Option<int> none = None;
        var result = from x in none
                     from y in Some(4)
                     select x + y;
        Option<int> expected = None;
        Assert.Equal(expected, result);
    }

    [Fact]
    public void SelectMany_SecondNone_ReturnsNone()
    {
        Option<int> none = None;
        var result = from x in Some(3)
                     from y in none
                     select x + y;
        Option<int> expected = None;
        Assert.Equal(expected, result);
    }



    [Fact]
    public void ForEach_Some_RunsAction()
    {
        int captured = 0;
        Some(42).ForEach(x => captured = x);
        Assert.Equal(42, captured);
    }

    [Fact]
    public void ForEach_None_DoesNotRunAction()
    {
        int captured = 0;
        Option<int> opt = None;
        opt.ForEach(x => captured = x);
        Assert.Equal(0, captured);
    }

    [Fact]
    public void Apply_CombinesSomeAndNoneFunctionsAndArguments()
    {
        Option<Func<int, int>> function = Some((int value) => value * 2);
        Option<Func<int, int>> noFunction = None;

        Assert.Equal(Some(10), function.Apply(Some(5)));
        Assert.Equal(None, function.Apply((Option<int>)None));
        Assert.Equal(None, noFunction.Apply(Some(5)));
        Assert.Equal(None, noFunction.Apply((Option<int>)None));
    }

    [Fact]
    public void CurriedApply_CombinesTwoAndThreeArguments()
    {
        Option<Func<int, int, int>> sum = Some((int left, int right) => left + right);
        Option<Func<int, int, int>> missing = None;

        Assert.Equal(Some(7), sum.Apply(Some(3)).Apply(Some(4)));
        Assert.Equal(None, missing.Apply(Some(3)));
    }

    [Fact]
    public void IsSomeAndValueUnsafe_HandleBothStates()
    {
        Assert.True(Some(5).Match(() => false, _ => true));
        Assert.False(((Option<int>)None).Match(() => false, _ => true));
        Assert.Equal(5, Some(5).Match(() => 0, value => value));
    }

    [Fact]
    public void OptionExtensions_ApplyMapAndTraverse_CoverAdditionalArityAndEnumerableBranches()
    {
        var add = Some((int left, int right) => left + right);
        Assert.Equal(Some(9), add.Apply(Some(4)).Apply(Some(5)));

        var ternary = Some((int a, int b, int c) => a + b + c);
        Assert.Equal(12, ternary.Apply(Some(3)).Apply(Some(4)).Apply(Some(5)).GetOrElse(0));

        Assert.Equal(Some(6), ((Option<int>)Some(2)).Map((int left, int right) => left + right)
            .Apply(Some(4)));
        Assert.Equal([Some(1), Some(2)], ((Option<int>)Some(7)).Traverse(value => new[] { value - 6, value - 5 }));
        Assert.True(((Option<int>)None).Traverse(_ => new[] { 1, 2 }).Single().IsNone());

        var fallbackCalls = 0;
        Assert.Equal(1, ((Option<int>)None).GetOrElse(() => ++fallbackCalls));
        Assert.Equal(1, fallbackCalls);
    }

    [Fact]
    public void OptionExtensions_ActionMatchAndValidation_CoverAdditionalBranches()
    {
        var captured = 0;
        ((Option<int>)Some(8)).Match(() =>
        {
            captured = -1;
        }, value =>
        {
            captured = value;
        });
        Assert.Equal(8, captured);
        ((Option<int>)None).Match(() =>
        {
            captured = -1;
        }, value =>
        {
            captured = value;
        });
        Assert.Equal(-1, captured);

        Assert.True(((Option<int>)Some(3)).ToValidation(() => Error("missing")).IsValid);
        Assert.False(((Option<int>)None).ToValidation(() => Error("missing")).IsValid);

        var actions = 0;
        ((Option<int>)Some(1)).ForEach(_ => actions++);
        Assert.Equal(1, actions);
    }

    [Fact]
    public async Task OptionExtensions_GetOrElseTask_UsesValueOrFallback()
    {
        var fallbackCalls = 0;
        var present = await ((Option<int>)Some(4)).GetOrElse(() =>
        {
            fallbackCalls++;
            return Task.FromResult(10);
        });
        var missing = await ((Option<int>)None).GetOrElse(() =>
        {
            fallbackCalls++;
            return Task.FromResult(11);
        });

        Assert.Equal(4, present);
        Assert.Equal(11, missing);
        Assert.Equal(1, fallbackCalls);
    }

    [Fact]
    public void OptionTypeConverter_ConvertsValuesNoneAndFailures()
    {
        var converter = new OptionTypeConverter(typeof(Option<int>));

        Assert.True(converter.CanConvertFrom(null, typeof(string)));
        Assert.False(converter.CanConvertFrom(null, typeof(int)));
        Assert.Throws<ArgumentException>(() => new OptionTypeConverter(typeof(int)));

        var value = Assert.IsAssignableFrom<Option<int>>(converter.ConvertFrom(
            null, CultureInfo.InvariantCulture, "42"));
        Assert.Equal(42, value.GetOrElse(0));
        Assert.True(Assert.IsAssignableFrom<Option<int>>(converter.ConvertFrom(
            null, CultureInfo.InvariantCulture, " ")).IsNone());

        Assert.ThrowsAny<Exception>(() => converter.ConvertFrom(
            null, CultureInfo.InvariantCulture, "not-an-int"));
        var exception = Record.Exception(() =>
            converter.ConvertFrom(null, CultureInfo.InvariantCulture, 42));
        Assert.IsAssignableFrom<NotSupportedException>(exception);
    }

    [Fact]
    public void OptionJsonConverter_HandlesNullBlankStringAndValueRoundTrips()
    {
        var factory = new OptionJsonConverterFactory();
        Assert.True(factory.CanConvert(typeof(Option<int>)));
        Assert.False(factory.CanConvert(typeof(int)));

        var options = new JsonSerializerOptions();
        options.Converters.Add(factory);

        Assert.True(JsonSerializer.Deserialize<Option<int>>("null", options).IsNone());
        Assert.True(JsonSerializer.Deserialize<Option<int>>("\"  \"", options).IsNone());
        Assert.Equal(Some(42), JsonSerializer.Deserialize<Option<int>>("\"42\"", options));
        Assert.Equal(Some(42), JsonSerializer.Deserialize<Option<int>>("42", options));
        Assert.Equal("null", JsonSerializer.Serialize((Option<int>)None, options));
        Assert.Equal("42", JsonSerializer.Serialize(Some(42), options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Option<Guid>>("\"not-a-guid\"", options));
    }

    [Fact]
    public void OptionConverters_RespectTypeConverterCultureAndJsonInvariantCulture()
    {
        var converter = new OptionTypeConverter(typeof(Option<decimal>));
        var value = Assert.IsAssignableFrom<Option<decimal>>(
            converter.ConvertFrom(null, CultureInfo.GetCultureInfo("fr-FR"), "1,5"));
        Assert.Equal(Some(1.5m), value);

        var options = new JsonSerializerOptions();
        options.Converters.Add(new OptionJsonConverterFactory());
        Assert.Equal(Some(1.5m), JsonSerializer.Deserialize<Option<decimal>>("\"1.5\"", options));
        Assert.Equal(Some(1.5m), JsonSerializer.Deserialize<Option<decimal>>("1.5", options));
        Assert.Equal("1.5", JsonSerializer.Serialize(value, options));
    }

    [Fact]
    public void OptionExtensions_BindEnumerableAndTraverseCoverEmptyBranches()
    {
        Option<int> none = None;
        var calls = 0;

        Assert.Equal([2, 4], ((Option<int>)Some(2)).Bind(value => new[] { value, value * 2 }));
        Assert.Empty(none.AsEnumerable());
        Assert.Equal(0, calls);
        Assert.Equal([Some(2), Some(4)], Some(2).Traverse(value => new[] { value, value * 2 }));
        Assert.Empty(Some(2).Traverse(_ => Array.Empty<int>()));
    }

    [Fact]
    public void Option_ImplicitNullEqualityAndObjectEqualityCoverNoneCases()
    {
        Option<string> fromNull = (string?)null!;
        Option<string> none = None;

        Assert.Equal(none, fromNull);
        Assert.True(fromNull.Equals(None));
        Assert.False(fromNull.Equals((object?)"not an option"));
        Assert.False(Some("value").Equals(None));
        Assert.Equal(none.GetHashCode(), fromNull.GetHashCode());
        Assert.Throws<ArgumentNullException>(() => Some<string>(null!));
    }

    [Fact]
    public void OptionExtensions_WhereAndFallbackAvoidUnneededCallbacks()
    {
        var predicateCalls = 0;
        var fallbackCalls = 0;
        Option<int> none = None;

        Assert.True(none.Where(_ =>
        {
            predicateCalls++;
            return true;
        }).IsNone());
        Assert.Equal(0, predicateCalls);
        Assert.Equal(8, Some(8).GetOrElse(() =>
        {
            fallbackCalls++;
            return 0;
        }));
        Assert.Equal(0, fallbackCalls);
        Assert.True(Some(8).OrElse(() =>
        {
            fallbackCalls++;
            return Some(9);
        }) == Some(8));
        Assert.Equal(0, fallbackCalls);
    }

    [Fact]
    public void OptionApply_CoversFourThroughNineArgumentFunctions()
    {
        var four = Some((int a, int b, int c, int d) => a + b + c + d);
        var five = Some((int a, int b, int c, int d, int e) => a + b + c + d + e);
        var six = Some((int a, int b, int c, int d, int e, int f) => a + b + c + d + e + f);
        var seven = Some((int a, int b, int c, int d, int e, int f, int g) => a + b + c + d + e + f + g);
        var eight = Some((int a, int b, int c, int d, int e, int f, int g, int h) => a + b + c + d + e + f + g + h);
        var nine = Some((int a, int b, int c, int d, int e, int f, int g, int h, int i) => a + b + c + d + e + f + g + h + i);

        Assert.Equal(Some(10), four.Apply(Some(1)).Apply(Some(2)).Apply(Some(3)).Apply(Some(4)));
        Assert.Equal(Some(15), five.Apply(Some(1)).Apply(Some(2)).Apply(Some(3)).Apply(Some(4)).Apply(Some(5)));
        Assert.Equal(Some(21), six.Apply(Some(1)).Apply(Some(2)).Apply(Some(3)).Apply(Some(4)).Apply(Some(5)).Apply(Some(6)));
        Assert.Equal(Some(28), seven.Apply(Some(1)).Apply(Some(2)).Apply(Some(3)).Apply(Some(4)).Apply(Some(5)).Apply(Some(6)).Apply(Some(7)));
        Assert.Equal(Some(36), eight.Apply(Some(1)).Apply(Some(2)).Apply(Some(3)).Apply(Some(4)).Apply(Some(5)).Apply(Some(6)).Apply(Some(7)).Apply(Some(8)));
        Assert.Equal(Some(45), nine.Apply(Some(1)).Apply(Some(2)).Apply(Some(3)).Apply(Some(4)).Apply(Some(5)).Apply(Some(6)).Apply(Some(7)).Apply(Some(8)).Apply(Some(9)));

        Assert.True(four.Apply((Option<int>)None).IsNone());
        Assert.True(five.Apply(Some(1)).Apply((Option<int>)None).IsNone());
        Assert.True(nine.Apply(Some(1)).Apply(Some(2)).Apply(Some(3)).Apply(Some(4))
            .Apply(Some(5)).Apply(Some(6)).Apply(Some(7)).Apply(Some(8)).Apply((Option<int>)None).IsNone());
    }

    [Fact]
    public void DefaultOption_IsNoneButDefaultValueCanBeSome()
    {
        Option<int> empty = default;
        Option<int> zero = 0;

        Assert.True(empty.IsNone());
        Assert.Equal(Some(0), zero);
        Assert.NotEqual(empty, zero);
    }

    [Fact]
    public void BindEnumerable_NoneSkipsBinderAndSomeCanReturnEmpty()
    {
        Option<int> none = None;
        var calls = 0;

        Assert.Empty(none.Bind(value =>
        {
            calls++;
            return (IEnumerable<int>)[value];
        }));
        Assert.Equal(0, calls);
        Assert.Empty(Some(1).Bind(_ => (IEnumerable<int>)Array.Empty<int>()));
    }

    [Fact]
    public void Apply_NoneDoesNotInvokeFunction()
    {
        var calls = 0;
        Option<Func<int, int>> function = Some<Func<int, int>>(value =>
        {
            calls++;
            return value * 2;
        });

        Assert.True(function.Apply((Option<int>)None).IsNone());
        Assert.Equal(0, calls);
        Assert.Equal(Some(8), function.Apply(Some(4)));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task MapAsync_HandlesBothOptionAndTaskInputs()
    {
        var calls = 0;
        Task<int> Map(int value)
        {
            calls++;
            return Task.FromResult(value * 2);
        }

        Option<int> none = None;
        Assert.True((await none.MapAsync(Map)).IsNone());
        Assert.True((await Task.FromResult(none).MapAsync(Map)).IsNone());
        Assert.Equal(0, calls);
        Assert.Equal(Some(6), await Some(3).MapAsync(Map));
        Assert.Equal(Some(8), await Task.FromResult(Some(4)).MapAsync(Map));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task MapAsync_PropagatesMapperFailure()
    {
        var failure = new InvalidOperationException("mapper");
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Some(3).MapAsync(_ => Task.FromException<int>(failure)));
        Assert.Same(failure, actual);
    }
}
