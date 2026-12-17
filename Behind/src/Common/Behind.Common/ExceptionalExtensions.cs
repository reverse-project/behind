using Unit = System.ValueTuple;

namespace Behind.Common;

public static partial class Exceptional
{
    extension<T, TR>(Exceptional<Func<T, TR>> @this)
    {
        public Exceptional<TR> Apply( Exceptional<T> arg)
            => @this.Match<Exceptional<TR>>(
                exception: ex => ex,
                success: func => arg.Match<Exceptional<TR>>(
                    exception: ex => ex,
                    success: t => new Exceptional<TR>(func(t))));
    }

    extension<T1, T2, TR>(Exceptional<Func<T1, T2, TR>> @this)
    {
        public Exceptional<Func<T2, TR>> Apply
            ( Exceptional<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.Curry!), arg);
    }

    extension<T1, T2, T3, TR>(Exceptional<Func<T1, T2, T3, TR>> @this)
    {
        public Exceptional<Func<T2, T3, TR>> Apply
            ( Exceptional<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst!), arg);
    }

    extension<T1, T2, T3, T4, TR>(Exceptional<Func<T1, T2, T3, T4, TR>> @this)
    {
        public Exceptional<Func<T2, T3, T4, TR>> Apply
            ( Exceptional<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst!), arg);
    }

    extension<T1, T2, T3, T4, T5, TR>(Exceptional<Func<T1, T2, T3, T4, T5, TR>> @this)
    {
        public Exceptional<Func<T2, T3, T4, T5, TR>> Apply
            ( Exceptional<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst!), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, TR>(Exceptional<Func<T1, T2, T3, T4, T5, T6, TR>> @this)
    {
        public Exceptional<Func<T2, T3, T4, T5, T6, TR>> Apply
            ( Exceptional<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst!), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, TR>(Exceptional<Func<T1, T2, T3, T4, T5, T6, T7, TR>> @this)
    {
        public Exceptional<Func<T2, T3, T4, T5, T6, T7, TR>> Apply
            ( Exceptional<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst!), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, T8, TR>(Exceptional<Func<T1, T2, T3, T4, T5, T6, T7, T8, TR>> @this)
    {
        public Exceptional<Func<T2, T3, T4, T5, T6, T7, T8, TR>> Apply
            ( Exceptional<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst!), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR>(Exceptional<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR>> @this)
    {
        public Exceptional<Func<T2, T3, T4, T5, T6, T7, T8, T9, TR>> Apply
            ( Exceptional<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst!), arg);
    }

    extension<TR>(Exceptional<TR> @this)
    {
        public Exceptional<TRr> Map<TRr>(Func<TR, TRr> func) =>
            @this.Match<Exceptional<TRr>>(
                exception => exception,
                value => func(value));
    }

    extension<TR>(Exceptional<TR> @this)
    {
        public Exceptional<Unit> ForEach(Action<TR> act)
            => Map(@this, act.ToFunc());
    }

    extension<TR>(Exceptional<TR> @this)
    {
        public Exceptional<TRr> Bind<TRr>(Func<TR, Exceptional<TRr>> func)
            => @this.Match<Exceptional<TRr>>(
                exception => exception,
                func);
    }

    extension<T>(Exceptional<T> @this)
    {
        public Exceptional<TR> Select<TR>(Func<T, TR> map) => @this.Map(map);
    }

    extension<T>(Exceptional<T> @this)
    {
        public Exceptional<TRr> SelectMany<TR, TRr>(
            Func<T, Exceptional<TR>> bind,
            Func<T, TR, TRr> project) =>
            @this.Match<Exceptional<TRr>>(
                exception => exception,
                value => bind(value).Match<Exceptional<TRr>>(
                    exception => exception,
                    bound => project(value, bound)));
    }
}
