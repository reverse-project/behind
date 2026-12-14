using Unit = System.ValueTuple;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common;

public static partial class FunctionalExtensions
{
    public static Exceptional<T> Exceptional<T>(T value) => new(value);
}

public readonly struct Exceptional<T>
{
    internal Option<Exception> Ex { get; }
    internal Option<T> Value { get; }

    public bool Success => !Value.IsNone();
    public bool Exception => !Ex.IsNone();

    internal Exceptional(Exception ex)
    {
        Ex = Some(ex);
        Value = None;
    }

    internal Exceptional(T right)
    {
        Value = Some(right);
        Ex = None;
    }

    public static implicit operator Exceptional<T>(Exception left) => new(left);
    public static implicit operator Exceptional<T>(T right) => new(right);

    public TR Match<TR>(Func<Exception, TR> exception, Func<T, TR> success)
    {
        var value = Value;
        return Ex.Match<TR>(
            () => value.Match(
                () => throw new InvalidOperationException("Exceptional does not contain a result."),
                success),
            exception);
    }

    public Unit Match(Action<Exception> exception, Action<T> success)
        => Match(exception.ToFunc(), success.ToFunc());

    public override string ToString()
        => Match(
            ex => $"Exception({ex.Message})",
            t => $"Success({t})");
}

public static partial class Exceptional
{
    public static Func<T, Exceptional<T>> Return<T>()
        => t => t;

    public static Exceptional<TR> Of<TR>(Exception left) => new(left);

    public static Exceptional<TR> Of<TR>(TR right) => new(right);

}