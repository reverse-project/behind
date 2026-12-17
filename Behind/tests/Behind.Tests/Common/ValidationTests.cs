namespace Behind.Tests.Common;

public class ValidationTests
{
    [Fact]
    public void EqualValidationResultsHaveEqualHashesForValuesAndErrors()
    {
        var missing = Error("missing");
        var invalid = Error("invalid");
        var firstError = Invalid<int>(missing, invalid);
        var sameError = Invalid<int>(missing, invalid);
        Assert.Equal(firstError, sameError);
        Assert.Equal(firstError.GetHashCode(), sameError.GetHashCode());
        Assert.Equal(Valid(42).GetHashCode(), Valid(42).GetHashCode());
    }


    [Fact]
    public void Valid_IsValidTrue()
    {
        var v = Valid(42);
        Assert.True(v.IsValid);
    }

    [Fact]
    public void Invalid_IsValidFalse()
    {
        var v = Invalid<int>(Error("bad"));
        Assert.False(v.IsValid);
    }

    [Fact]
    public void ImplicitFromT_IsValid()
    {
        Validation<int> v = 42;
        Assert.True(v.IsValid);
    }

    [Fact]
    public void ImplicitFromError_IsInvalid()
    {
        Validation<int> v = Error("problem");
        Assert.False(v.IsValid);
    }

    [Fact]
    public void ImplicitFromInvalid_IsInvalid()
    {
        Validation<int> v = Invalid(Error("x"), Error("y"));
        Assert.False(v.IsValid);
    }



    [Fact]
    public void Match_Valid_ReturnsValidBranchResult()
    {
        var result = Valid(10).Match(errs => -1, v => v * 2);
        Assert.Equal(20, result);
    }

    [Fact]
    public void Match_Invalid_ReturnsInvalidBranchResult()
    {
        var result = Invalid<int>(Error("oops")).Match(errs => -1, v => v * 2);
        Assert.Equal(-1, result);
    }

    [Fact]
    public void Match_Invalid_PassesErrorsToInvalidBranch()
    {
        var errorMsg = "bad input";
        var errors = Invalid<int>(Error(errorMsg))
            .Match(errs => errs.Select(e => e.Message.GetOrElse("")).ToList(), _ => new List<string>());
        Assert.Contains(errorMsg, errors);
    }



    [Fact]
    public void Map_Valid_TransformsValue()
    {
        var result = Valid(5).Map(x => x * 3);
        Assert.True(result.IsValid);
        var value = result.Match(_ => -1, v => v);
        Assert.Equal(15, value);
    }

    [Fact]
    public void Map_Invalid_PassesThroughErrors()
    {
        var result = Invalid<int>(Error("err")).Map(x => x * 3);
        Assert.False(result.IsValid);
    }



    [Fact]
    public void Apply_ValidFuncAndValidValue_ReturnsValid()
    {
        Validation<Func<int, int>> f = Valid<Func<int, int>>(x => x * 2);
        var result = f.Apply(Valid(5));
        var value = result.Match(_ => -1, v => v);
        Assert.Equal(10, value);
    }

    [Fact]
    public void Apply_ValidFuncAndInvalidValue_ReturnsInvalid()
    {
        Validation<Func<int, int>> f = Valid<Func<int, int>>(x => x * 2);
        var result = f.Apply(Invalid<int>(Error("bad value")));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Apply_InvalidFuncAndValidValue_ReturnsInvalid()
    {
        Validation<Func<int, int>> f = Invalid<Func<int, int>>(Error("bad func"));
        var result = f.Apply(Valid(5));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Apply_BothInvalid_AccumulatesErrors()
    {
        Validation<Func<int, int>> f = Invalid<Func<int, int>>(Error("bad func"));
        Validation<int> v = Invalid<int>(Error("bad value"));
        var result = f.Apply(v);
        Assert.False(result.IsValid);
        var errorCount = result.Match(errs => errs.Count(), _ => 0);
        Assert.Equal(2, errorCount);
    }



    [Fact]
    public void Bind_Valid_AppliesFunction()
    {
        var result = Valid(5).Bind(x => x > 3 ? Valid(x * 2) : Invalid<int>(Error("too small")));
        var value = result.Match(_ => -1, v => v);
        Assert.Equal(10, value);
    }

    [Fact]
    public void Bind_Valid_FunctionReturnsInvalid_ReturnsInvalid()
    {
        var result = Valid(1).Bind(x => x > 10 ? Valid(x) : Invalid<int>(Error("too small")));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Bind_Invalid_DoesNotCallFunction()
    {
        bool called = false;
        var result = Invalid<int>(Error("err")).Bind(x =>
        {
            called = true;
            return Valid(x);
        });
        Assert.False(called);
        Assert.False(result.IsValid);
    }



    [Fact]
    public void Select_Valid_TransformsValue()
    {
        var result = from x in Valid(4) select x * 3;
        var value = result.Match(_ => -1, v => v);
        Assert.Equal(12, value);
    }

    [Fact]
    public void Select_Invalid_ReturnsInvalid()
    {
        var result = from x in Invalid<int>(Error("err")) select x * 3;
        Assert.False(result.IsValid);
    }



    [Fact]
    public void SelectMany_BothValid_ReturnsProjected()
    {
        var result = from x in Valid(3)
                     from y in Valid(4)
                     select x + y;
        var value = result.Match(_ => -1, v => v);
        Assert.Equal(7, value);
    }

    [Fact]
    public void SelectMany_FirstInvalid_ReturnsInvalid()
    {
        var result = from x in Invalid<int>(Error("e1"))
                     from y in Valid(4)
                     select x + y;
        Assert.False(result.IsValid);
    }

    [Fact]
    public void SelectMany_SecondInvalid_ReturnsInvalid()
    {
        var result = from x in Valid(3)
                     from y in Invalid<int>(Error("e2"))
                     select x + y;
        Assert.False(result.IsValid);
    }



    [Fact]
    public void ToString_Valid_ContainsValue()
    {
        var str = Valid(42).ToString();
        Assert.Contains("42", str);
    }

    [Fact]
    public void ToString_Invalid_ContainsInvalid()
    {
        var str = Invalid<int>(Error("oops")).ToString();
        Assert.Contains("Invalid", str);
    }

    [Fact]
    public void ValidationExtensions_GetOrElseDoForEachAndCurriedApply()
    {
        Assert.Equal(9, Valid(9).GetOrElse(1));
        Assert.Equal(3, Invalid<int>(Error("bad")).GetOrElse(3));
        Assert.Equal(5, Invalid<int>(Error("bad")).GetOrElse(() => 5));

        var captured = 0;
        Assert.True(Valid(7).Do(value => captured = value).IsValid);
        Assert.Equal(7, captured);
        Assert.False(Invalid<int>(Error("bad")).Do(_ => captured = 99).IsValid);
        Assert.Equal(7, captured);

        Validation<Func<int, int, int>> sum = Valid<Func<int, int, int>>((left, right) => left + right);
        Assert.Equal(11, sum.Apply(Valid(5)).Apply(Valid(6)).Match(_ => -1, value => value));
    }

    [Fact]
    public void Validation_FailAndEquality_ExerciseAdditionalConstructors()
    {
        var errors = new[] { Error("first"), Error("second") };
        var first = Validation<int>.Fail(errors);
        var second = Validation<int>.Fail(Error("different"));
        var equivalent = Validation<int>.Fail(errors);

        Assert.False(first.IsValid);
        Assert.False(second.IsValid);
        Assert.True(first.Equals(equivalent));
        Assert.False(first.Equals(second));
        Assert.True(Valid(4).Equals(Valid(4)));
        Assert.False(Valid(4).Equals(Valid(5)));
        Assert.False(first.AsEnumerable().MoveNext());
        Assert.Contains("Invalid", first.ToString());
    }

    [Fact]
    public void ValidationExtensions_FallbackAndForEach_RespectValidity()
    {
        var fallbackCalls = 0;
        Assert.Equal(6, Valid(6).GetOrElse(() => ++fallbackCalls));
        Assert.Equal(0, fallbackCalls);

        var actionCalls = 0;
        Assert.True(Valid(3).ForEach(value => actionCalls += value).IsValid);
        Assert.Equal(3, actionCalls);
        Assert.False(Invalid<int>(Error("bad")).ForEach(_ => actionCalls++).IsValid);
        Assert.Equal(3, actionCalls);
    }

    [Fact]
    public void ValidationExtensions_CurriedApply_PropagatesAndAccumulatesErrors()
    {
        Validation<Func<int, int, int>> invalidFunction = Invalid<Func<int, int, int>>(Error("function"));
        var invalidArgument = Invalid<int>(Error("argument"));

        var functionFailure = invalidFunction.Apply(Valid(2)).Apply(Valid(3));
        var argumentFailure = ((Validation<Func<int, int, int>>)Valid<Func<int, int, int>>((a, b) => a + b))
            .Apply(invalidArgument).Apply(Valid(3));
        var accumulated = invalidFunction.Apply(invalidArgument);

        Assert.Equal(1, functionFailure.Match(errors => errors.Count(), _ => 0));
        Assert.Equal(1, argumentFailure.Match(errors => errors.Count(), _ => 0));
        Assert.Equal(2, accumulated.Match(errors => errors.Count(), _ => 0));
    }

    [Fact]
    public void ValidationApply_CoversThreeThroughNineArgumentFunctionsAndErrors()
    {
        Validation<Func<int, int, int, int>> three = Valid<Func<int, int, int, int>>((a, b, c) => a + b + c);
        Validation<Func<int, int, int, int, int>> four = Valid<Func<int, int, int, int, int>>((a, b, c, d) => a + b + c + d);
        Validation<Func<int, int, int, int, int, int>> five = Valid<Func<int, int, int, int, int, int>>((a, b, c, d, e) => a + b + c + d + e);
        Validation<Func<int, int, int, int, int, int, int>> six = Valid<Func<int, int, int, int, int, int, int>>((a, b, c, d, e, f) => a + b + c + d + e + f);
        Validation<Func<int, int, int, int, int, int, int, int>> seven = Valid<Func<int, int, int, int, int, int, int, int>>((a, b, c, d, e, f, g) => a + b + c + d + e + f + g);
        Validation<Func<int, int, int, int, int, int, int, int, int>> eight = Valid<Func<int, int, int, int, int, int, int, int, int>>((a, b, c, d, e, f, g, h) => a + b + c + d + e + f + g + h);
        Validation<Func<int, int, int, int, int, int, int, int, int, int>> nine = Valid<Func<int, int, int, int, int, int, int, int, int, int>>((a, b, c, d, e, f, g, h, i) => a + b + c + d + e + f + g + h + i);

        Assert.Equal(6, three.Apply(Valid(1)).Apply(Valid(2)).Apply(Valid(3)).Match(_ => -1, value => value));
        Assert.Equal(10, four.Apply(Valid(1)).Apply(Valid(2)).Apply(Valid(3)).Apply(Valid(4)).Match(_ => -1, value => value));
        Assert.Equal(15, five.Apply(Valid(1)).Apply(Valid(2)).Apply(Valid(3)).Apply(Valid(4)).Apply(Valid(5)).Match(_ => -1, value => value));
        Assert.Equal(21, six.Apply(Valid(1)).Apply(Valid(2)).Apply(Valid(3)).Apply(Valid(4)).Apply(Valid(5)).Apply(Valid(6)).Match(_ => -1, value => value));
        Assert.Equal(28, seven.Apply(Valid(1)).Apply(Valid(2)).Apply(Valid(3)).Apply(Valid(4)).Apply(Valid(5)).Apply(Valid(6)).Apply(Valid(7)).Match(_ => -1, value => value));
        Assert.Equal(36, eight.Apply(Valid(1)).Apply(Valid(2)).Apply(Valid(3)).Apply(Valid(4)).Apply(Valid(5)).Apply(Valid(6)).Apply(Valid(7)).Apply(Valid(8)).Match(_ => -1, value => value));
        Assert.Equal(45, nine.Apply(Valid(1)).Apply(Valid(2)).Apply(Valid(3)).Apply(Valid(4)).Apply(Valid(5)).Apply(Valid(6)).Apply(Valid(7)).Apply(Valid(8)).Apply(Valid(9)).Match(_ => -1, value => value));

        Validation<int> badFirst = Invalid<int>(Error("first"));
        Validation<int> badLast = Invalid<int>(Error("last"));
        var firstFailure = nine.Apply(badFirst).Apply(Valid(2)).Apply(Valid(3)).Apply(Valid(4))
            .Apply(Valid(5)).Apply(Valid(6)).Apply(Valid(7)).Apply(Valid(8)).Apply(Valid(9));
        var lastFailure = nine.Apply(Valid(1)).Apply(Valid(2)).Apply(Valid(3)).Apply(Valid(4))
            .Apply(Valid(5)).Apply(Valid(6)).Apply(Valid(7)).Apply(Valid(8)).Apply(badLast);
        var bothFailures = ((Validation<Func<int, int, int>>)
                Invalid<Func<int, int, int>>(Error("function")))
            .Apply(badFirst);

        Assert.Equal("first", firstFailure.Match(errors => errors.Single().ToString(), _ => ""));
        Assert.Equal("last", lastFailure.Match(errors => errors.Single().ToString(), _ => ""));
        Assert.Equal(["function", "first"], bothFailures.Match(
            errors => errors.Select(error => error.ToString()).ToArray(),
            _ => Array.Empty<string>()));
    }

    [Fact]
    public void ValidationValue_MatchEnumerationAndInvalidFactoryCoverBothStates()
    {
        var observed = 0;
        Valid(12).Match(_ => observed = -1, value => observed = value);
        Assert.Equal(12, observed);

        var invalid = Validation<int>.Fail(Array.Empty<Error>());
        invalid.Match(_ => observed = 0, value => observed = value);
        Assert.Equal(0, observed);
        Assert.False(invalid.AsEnumerable().MoveNext());
        var enumerator = Valid(12).AsEnumerable();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(12, enumerator.Current);
        Assert.False(enumerator.MoveNext());
        Assert.True(invalid.Equals((object?)invalid));
        Assert.False(invalid.Equals((object?)null));
        Assert.Equal(Validation<int>.Return(7), Valid(7));
    }

    [Fact]
    public void BindAndForEach_PreserveOriginalErrorsWithoutInvokingCallbacks()
    {
        var first = Error("first");
        var second = Error("second");
        var invalid = Invalid<int>(first, second);
        var calls = 0;

        var bound = invalid.Bind(value =>
        {
            calls++;
            return Valid(value + 1);
        });
        var iterated = invalid.ForEach(_ => calls++);

        Assert.Equal(0, calls);
        Assert.Equal(new[] { first, second }, bound.Match(errors => errors.ToArray(), _ => []));
        Assert.Equal(new[] { first, second }, iterated.Match(errors => errors.ToArray(), _ => []));
    }

    [Fact]
    public void Apply_AccumulatesErrorsInFunctionThenArgumentOrder()
    {
        var functionError = Error("function");
        var argumentError = Error("argument");
        Validation<Func<int, int>> function = Invalid<Func<int, int>>(functionError);

        var result = function.Apply(Invalid<int>(argumentError));

        Assert.Equal(new[] { functionError, argumentError },
            result.Match(errors => errors.ToArray(), _ => []));
    }

    [Fact]
    public void ValidDefaultValue_IsNotAnInvalidValidation()
    {
        var value = Valid(0);
        Assert.True(value.IsValid);
        Assert.Equal(0, value.GetOrElse(99));
        Assert.Equal(0, value.Bind(number => Valid(number)).GetOrElse(99));
    }
}
