using Unit = System.ValueTuple;

namespace Behind.Common;

using static FunctionalExtensions;

public static partial class FunctionalExtensions
{
    public static Validation<T> Valid<T>(T value) => new(value);

    public static Validation.Invalid Invalid(params Error[] errors) => new(errors);
    public static Validation<TR> Invalid<TR>(params Error[] errors) => new Validation.Invalid(errors);
    public static Validation.Invalid Invalid(IEnumerable<Error> errors) => new(errors);
    public static Validation<TR> Invalid<TR>(IEnumerable<Error> errors) => new Validation.Invalid(errors);
}

public readonly struct Validation<T> : IEquatable<Validation<T>>
{
    internal IEnumerable<Error> Errors { get; }
    private readonly Option<T> _value;

    public bool IsValid { get; }

    public static Func<T, Validation<T>> Return = Valid;

    public static Validation<T> Fail(IEnumerable<Error> errors) => new(errors);

    public static Validation<T> Fail(params Error[] errors) => new(errors.AsEnumerable());

    private Validation(IEnumerable<Error> errors)
    {
        IsValid = false;
        Errors = errors;
        _value = None;
    }

    internal Validation(T right)
    {
        IsValid = true;
        _value = Some(right);
        Errors = Enumerable.Empty<Error>();
    }

    public static implicit operator Validation<T>(Error error)
        => new([error]);

    public static implicit operator Validation<T>(Validation.Invalid left)
        => new(left.Errors);

    public static implicit operator Validation<T>(T right) => Valid(right);

    public TR Match<TR>(Func<IEnumerable<Error>, TR> invalid, Func<T, TR> valid)
    {
        if (!IsValid)
        {
            return invalid(Errors);
        }

        var value = _value;
        return value.Match(
            () => throw new InvalidOperationException("Valid validation does not contain a value."),
            valid);
    }

    public Unit Match(Action<IEnumerable<Error>> invalid, Action<T> valid)
        => Match(invalid.ToFunc(), valid.ToFunc());

    public IEnumerator<T> AsEnumerable() => _value.AsEnumerable().GetEnumerator();

    public override string ToString()
    {
        if (!IsValid)
        {
            return $"Invalid([{string.Join(", ", Errors)}])";
        }

        var value = _value;
        return value.Match(
            () => throw new InvalidOperationException("Valid validation does not contain a value."),
            item => $"Valid({item})");
    }

    public override bool Equals(object? obj) => ToString() == obj?.ToString();

    public bool Equals(Validation<T> other)
    {
        return IsValid == other.IsValid
               && Errors.SequenceEqual(other.Errors)
               && _value.Equals(other._value);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();

        hash.Add(IsValid);
        hash.Add(_value);

        foreach (var error in Errors)
        {
            hash.Add(error);
        }

        return hash.ToHashCode();
    }
}

public static partial class Validation
{
    public struct Invalid
    {
        internal IEnumerable<Error> Errors;

        public Invalid(IEnumerable<Error> errors)
        {
            Errors = errors;
        }
    }

}