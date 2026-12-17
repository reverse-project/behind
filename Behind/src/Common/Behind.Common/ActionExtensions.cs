using Unit = System.ValueTuple;

namespace Behind.Common;

using static FunctionalExtensions;

public static class ActionExtensions
{
    extension(Action action)
    {
        public Func<Unit> ToFunc()
            => () => { action(); return Unit(); };
    }

    extension<T>(Action<T> action)
    {
        public Func<T, Unit> ToFunc()
            => t => { action(t); return Unit(); };
    }

    extension<T1, T2>(Action<T1, T2> action)
    {
        public Func<T1, T2, Unit> ToFunc()
            => (T1 t1, T2 t2) => { action(t1, t2); return Unit(); };
    }
}