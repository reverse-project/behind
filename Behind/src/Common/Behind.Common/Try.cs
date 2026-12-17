namespace Behind.Common;

public delegate Exceptional<T> Try<T>();

public static partial class FunctionalExtensions
{
    public static Try<T> Try<T>(Func<T> f) => () => f();
}
