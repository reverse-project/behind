using Unit = System.ValueTuple;
using Behind.Common.Option;

namespace Behind.Common
{
    using static FunctionalExtensions;

    public static class OptionExtensions
    {
        extension<T, TR>(Option<Func<T, TR>> @this)
        {
            public Option<TR> Apply
                ( Option<T> arg)
                => @this.Match(
                    () => None,
                    (func) => arg.Match(
                        () => None,
                        (val) => Some(func(val))));
        }

        extension<T1, T2, TR>(Option<Func<T1, T2, TR>> @this)
        {
            public Option<Func<T2, TR>> Apply
                ( Option<T1> arg)
                => Apply(
                    Map(@this, FunctionalExtensions.Curry), arg);
        }

        extension<T1, T2, T3, TR>(Option<Func<T1, T2, T3, TR>> @this)
        {
            public Option<Func<T2, T3, TR>> Apply
                ( Option<T1> arg)
                => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
        }

        extension<T1, T2, T3, T4, TR>(Option<Func<T1, T2, T3, T4, TR>> @this)
        {
            public Option<Func<T2, T3, T4, TR>> Apply
                ( Option<T1> arg)
                => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
        }

        extension<T1, T2, T3, T4, T5, TR>(Option<Func<T1, T2, T3, T4, T5, TR>> @this)
        {
            public Option<Func<T2, T3, T4, T5, TR>> Apply
                ( Option<T1> arg)
                => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
        }

        extension<T1, T2, T3, T4, T5, T6, TR>(Option<Func<T1, T2, T3, T4, T5, T6, TR>> @this)
        {
            public Option<Func<T2, T3, T4, T5, T6, TR>> Apply
                ( Option<T1> arg)
                => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
        }

        extension<T1, T2, T3, T4, T5, T6, T7, TR>(Option<Func<T1, T2, T3, T4, T5, T6, T7, TR>> @this)
        {
            public Option<Func<T2, T3, T4, T5, T6, T7, TR>> Apply
                ( Option<T1> arg)
                => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
        }

        extension<T1, T2, T3, T4, T5, T6, T7, T8, TR>(Option<Func<T1, T2, T3, T4, T5, T6, T7, T8, TR>> @this)
        {
            public Option<Func<T2, T3, T4, T5, T6, T7, T8, TR>> Apply
                ( Option<T1> arg)
                => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
        }

        extension<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR>(Option<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR>> @this)
        {
            public Option<Func<T2, T3, T4, T5, T6, T7, T8, T9, TR>> Apply
                ( Option<T1> arg)
                => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
        }

        extension<T>(Option<T> optT)
        {
            public Option<TR> Bind<TR>
                ( Func<T, Option<TR>> f)
                => optT.Match(
                    () => None,
                    (t) => f(t));
        }

        extension<T>(Option<T> @this)
        {
            public IEnumerable<TR> Bind<TR>
                ( Func<T, IEnumerable<TR>> func)
                => @this.AsEnumerable().Bind(func);
        }

        extension<T>(Option<T> @this)
        {
            public Option<Unit> ForEach(Action<T> action)
                => Map(@this, action.ToFunc());
        }

        extension(None _)
        {
            public Option<TR> Map<T, TR>
                ( Func<T, TR> f)
                => None;
        }

        extension<T>(Some<T> some)
        {
            public Option<TR> Map<TR>
                ( Func<T, TR> f)
                => Some(f(some.Value));
        }

        extension<T>(Option<T> optT)
        {
            public Option<TR> Map<TR>
                ( Func<T, TR> f)
                => optT.Match(
                    () => None,
                    (t) => Some(f(t)));
        }

        extension<T1>(Option<T1> @this)
        {
            public Option<Func<T2, TR>> Map<T2, TR>
                ( Func<T1, T2, TR> func)
                => @this.Map(FunctionalExtensions.Curry(func));
        }

        extension<T1>(Option<T1> @this)
        {
            public Option<Func<T2, T3, TR>> Map<T2, T3, TR>
                ( Func<T1, T2, T3, TR> func)
                => @this.Map(FunctionalExtensions.CurryFirst(func));
        }

        extension<T>(Option<T> @this)
        {
            public IEnumerable<Option<TR>> Traverse<TR>(Func<T, IEnumerable<TR>> func)
                => @this.Match(
                    () => List((Option<TR>)None),
                    (t) => func(t).Map(r => Some(r)));
        }

        extension<T>(Option<T> @this)
        {
            public Unit Match(Action none, Action<T> some)
                => @this.Match(ActionExtensions.ToFunc(none), ActionExtensions.ToFunc(some));
        }

        extension<T>(Option<T> @this)
        {
            public bool IsNone()
                => @this.Match(
                    () => true,
                    (_) => false);
        }

        extension<T>(Option<T> @this)
        {
            internal bool IsSome()
                => @this.Match(
                    () => false,
                    (_) => true);
        }

        extension<T>(Option<T> @this)
        {
            internal T ValueUnsafe()
                => @this.Match(
                    () => { throw new InvalidOperationException(); },
                    (t) => t);
        }

        extension<T>(Option<T> opt)
        {
            public T GetOrElse(T defaultValue)
                => opt.Match(
                    () => defaultValue,
                    (t) => t);
        }

        extension<T>(Option<T> opt)
        {
            public T GetOrElse(Func<T> fallback)
                => opt.Match(
                    () => fallback(),
                    (t) => t);
        }

        extension<T>(Option<T> opt)
        {
            public Task<T> GetOrElse(Func<Task<T>> fallback)
                => opt.Match(
                    () => fallback(),
                    (t) => Async(t));
        }

        extension<T>(Option<T> left)
        {
            public Option<T> OrElse(Option<T> right)
                => left.Match(
                    () => right,
                    (_) => left);
        }

        extension<T>(Option<T> left)
        {
            public Option<T> OrElse(
                Func<Option<T>> right)
                => left.Match(
                    () => right(),
                    (_) => left);
        }


        extension<T>(Option<T> opt)
        {
            public Validation<T> ToValidation(Func<Error> error)
                => opt.Match(
                    () => Invalid(error()),
                    (t) => Valid(t));
        }

        extension<T>(Option<T> @this)
        {
            public Option<TR> Select<TR>(Func<T, TR> func)
                => @this.Map(func);
        }

        extension<T>(Option<T> optT)
        {
            public Option<T> Where
                ( Func<T, bool> predicate)
                => optT.Match(
                    () => None,
                    (t) => predicate(t) ? optT : None);
        }

        extension<T>(Option<T> opt)
        {
            public Option<TRr> SelectMany<TR, TRr>
                ( Func<T, Option<TR>> bind, Func<T, TR, TRr> project)
                => opt.Match(
                    () => None,
                    (t) => bind(t).Match(
                        () => None,
                        (r) => Some(project(t, r))));
        }
    }
}
