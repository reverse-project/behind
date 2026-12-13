using Unit = System.ValueTuple;

namespace Behind.Common;

using static FunctionalExtensions;

public static partial class FunctionalExtensions
{
    public static Task<T> Async<T>(T t) => Task.FromResult(t);
}

public static class TaskExtensions
{
    extension<T, TR>(Task<Func<T, TR>> f)
    {
        public async Task<TR> Apply
            ( Task<T> arg)
            => (await f.ConfigureAwait(false))(await arg.ConfigureAwait(false));
    }

    extension<T1, T2, TR>(Task<Func<T1, T2, TR>> f)
    {
        public Task<Func<T2, TR>> Apply
            ( Task<T1> arg)
            => Apply(f.Map(FunctionalExtensions.Curry), arg);
    }

    extension<T1, T2, T3, TR>(Task<Func<T1, T2, T3, TR>> @this)
    {
        public Task<Func<T2, T3, TR>> Apply
            ( Task<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, TR>(Task<Func<T1, T2, T3, T4, TR>> @this)
    {
        public Task<Func<T2, T3, T4, TR>> Apply
            ( Task<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, TR>(Task<Func<T1, T2, T3, T4, T5, TR>> @this)
    {
        public Task<Func<T2, T3, T4, T5, TR>> Apply
            ( Task<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, TR>(Task<Func<T1, T2, T3, T4, T5, T6, TR>> @this)
    {
        public Task<Func<T2, T3, T4, T5, T6, TR>> Apply
            ( Task<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, TR>(Task<Func<T1, T2, T3, T4, T5, T6, T7, TR>> @this)
    {
        public Task<Func<T2, T3, T4, T5, T6, T7, TR>> Apply
            ( Task<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, T8, TR>(Task<Func<T1, T2, T3, T4, T5, T6, T7, T8, TR>> @this)
    {
        public Task<Func<T2, T3, T4, T5, T6, T7, T8, TR>> Apply
            ( Task<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR>(Task<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR>> @this)
    {
        public Task<Func<T2, T3, T4, T5, T6, T7, T8, T9, TR>> Apply
            ( Task<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T>(Task<T> task)
    {
        public async Task<TR> Map<TR>
            ( Func<T, TR> f)
            => f(await task.ConfigureAwait(false));
    }

    extension(Task task)
    {
        public async Task<TR> Map<TR>
            ( Func<TR> f)
        {
            await task;
            return f();
        }
    }

    extension<T1>(Task<T1> @this)
    {
        public Task<Func<T2, TR>> Map<T2, TR>
            ( Func<T1, T2, TR> func)
            => @this.Map(func.Curry());
    }

    extension<T1>(Task<T1> @this)
    {
        public Task<Func<T2, T3, TR>> Map<T2, T3, TR>
            ( Func<T1, T2, T3, TR> func)
            => @this.Map(func.CurryFirst());
    }

    extension<T1>(Task<T1> @this)
    {
        public Task<Func<T2, T3, T4, TR>> Map<T2, T3, T4, TR>
            ( Func<T1, T2, T3, T4, TR> func)
            => @this.Map(func.CurryFirst());
    }

    extension<T1>(Task<T1> @this)
    {
        public Task<Func<T2, T3, T4, T5, TR>> Map<T2, T3, T4, T5, TR>
            ( Func<T1, T2, T3, T4, T5, TR> func)
            => @this.Map(func.CurryFirst());
    }

    extension<T1>(Task<T1> @this)
    {
        public Task<Func<T2, T3, T4, T5, T6, TR>> Map<T2, T3, T4, T5, T6, TR>
            ( Func<T1, T2, T3, T4, T5, T6, TR> func)
            => @this.Map(func.CurryFirst());
    }

    extension<T1>(Task<T1> @this)
    {
        public Task<Func<T2, T3, T4, T5, T6, T7, TR>> Map<T2, T3, T4, T5, T6, T7, TR>
            ( Func<T1, T2, T3, T4, T5, T6, T7, TR> func)
            => @this.Map(func.CurryFirst());
    }

    extension<T1>(Task<T1> @this)
    {
        public Task<Func<T2, T3, T4, T5, T6, T7, T8, TR>> Map<T2, T3, T4, T5, T6, T7, T8, TR>
            ( Func<T1, T2, T3, T4, T5, T6, T7, T8, TR> func)
            => @this.Map(func.CurryFirst());
    }

    extension<T1>(Task<T1> @this)
    {
        public Task<Func<T2, T3, T4, T5, T6, T7, T8, T9, TR>> Map<T2, T3, T4, T5, T6, T7, T8, T9, TR>
            ( Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR> func)
            => @this.Map(func.CurryFirst());
    }

    extension<T>(Task<T> task)
    {
        public Task<TR> Map<TR>
            ( Func<Exception, TR> faulted, Func<T, TR> completed)
            => task.ContinueWith(t =>
                t.Status == TaskStatus.Faulted
                    ? faulted(t.Exception!)
                    : completed(t.Result));
    }

    extension<T>(Task<T> @this)
    {
        public Task<Unit> ForEach(Action<T> continuation)
            => @this.ContinueWith(t => continuation.ToFunc()(t.Result)
                , TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    extension<T>(Task<T> task)
    {
        public async Task<TR> Bind<TR>
            ( Func<T, Task<TR>> f)
            => await f(await task.ConfigureAwait(false)).ConfigureAwait(false);
    }


    extension<T>(Task<T> task)
    {
        public Task<T> OrElse
            ( Func<Task<T>> fallback)
            => task.ContinueWith(t =>
                    t.Status == TaskStatus.Faulted
                        ? fallback()
                        : Task.FromResult(t.Result)
                )
                .Unwrap();
    }


    extension<T>(Task<T> task)
    {
        public Task<T> Recover
            ( Func<Exception, T> fallback)
            => task.ContinueWith(t =>
                t.Status == TaskStatus.Faulted
                    ? fallback(t.Exception!)
                    : t.Result);
    }

    extension<T>(Task<T> task)
    {
        public Task<T> RecoverWith
            ( Func<Exception, Task<T>> fallback)
            => task.ContinueWith(t =>
                t.Status == TaskStatus.Faulted
                    ? fallback(t.Exception!)
                    : Task.FromResult(t.Result)
            ).Unwrap();
    }

    extension<T>(Task<T> task)
    {
        public async Task<TRr> SelectMany<TR, TRr>
            ( Func<T, Task<TR>> bind, Func<T, TR, TRr> project)
        {
            T t = await task;
            TR r = await bind(t);
            return project(t, r);
        }
    }

    extension(Task task)
    {
        public async Task<TRr> SelectMany<TR, TRr>
            ( Func<Unit, Task<TR>> bind, Func<Unit, TR, TRr> project)
        {
            await task;
            TR r = await bind(Unit());
            return project(Unit(), r);
        }
    }

    extension<T>(Task<T> task)
    {
        public async Task<TR> Select<TR>(Func<T, TR> f)
            => f(await task);
    }

    extension<T>(Task<T> source)
    {
        public async Task<T> Where(Func<T, bool> predicate)
        {
            T t = await source;
            if (!predicate(t))
            {
                throw new OperationCanceledException();
            }

            return t;
        }
    }

    extension<T>(Task<T> source)
    {
        public async Task<TV> Join<TU, TK, TV>(Task<TU> inner,
            Func<T, TK> outerKeySelector, Func<TU, TK> innerKeySelector,
            Func<T, TU, TV> resultSelector)
        {
            await Task.WhenAll(source, inner);
            if (!EqualityComparer<TK>.Default.Equals(
                    outerKeySelector(source.Result), innerKeySelector(inner.Result)))
            {
                throw new OperationCanceledException();
            }

            return resultSelector(source.Result, inner.Result);
        }
    }

    extension<T>(Task<T> source)
    {
        public async Task<TV> GroupJoin<TU, TK, TV>(Task<TU> inner,
            Func<T, TK> outerKeySelector, Func<TU, TK> innerKeySelector,
            Func<T, Task<TU>, TV> resultSelector)
        {
            T t = await source;
            return resultSelector(t,
                inner.Where(u => EqualityComparer<TK>.Default.Equals(
                    outerKeySelector(t), innerKeySelector(u))));
        }
    }

}