using Unit = System.ValueTuple;

namespace Behind.Common;

using static FunctionalExtensions;

public static partial class Validation
{
    extension<T>(Validation<T> opt)
    {
        public T GetOrElse(T defaultValue)
            => opt.Match(
                _ => defaultValue,
                t => t);
    }

    extension<T>(Validation<T> opt)
    {
        public T GetOrElse(Func<T> fallback)
            => opt.Match(
                _ => fallback(),
                t => t);
    }

    extension<T, TR>(Validation<Func<T, TR>> valF)
    {
        public Validation<TR> Apply(Validation<T> valT)
            => valF.Match(
                valid: f => valT.Match(
                    valid: t => Valid(f(t)),
                    invalid: Invalid<TR>),
                invalid: errF => valT.Match(
                    valid: _ => Invalid<TR>(errF),
                    invalid: errT => Invalid<TR>(errF.Concat(errT))));
    }

    extension<T1, T2, TR>(Validation<Func<T1, T2, TR>> @this)
    {
        public Validation<Func<T2, TR>> Apply
            ( Validation<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.Curry), arg);
    }

    extension<T1, T2, T3, TR>(Validation<Func<T1, T2, T3, TR>> @this)
    {
        public Validation<Func<T2, T3, TR>> Apply
            ( Validation<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, TR>(Validation<Func<T1, T2, T3, T4, TR>> @this)
    {
        public Validation<Func<T2, T3, T4, TR>> Apply
            ( Validation<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, TR>(Validation<Func<T1, T2, T3, T4, T5, TR>> @this)
    {
        public Validation<Func<T2, T3, T4, T5, TR>> Apply
            ( Validation<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, TR>(Validation<Func<T1, T2, T3, T4, T5, T6, TR>> @this)
    {
        public Validation<Func<T2, T3, T4, T5, T6, TR>> Apply
            ( Validation<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, TR>(Validation<Func<T1, T2, T3, T4, T5, T6, T7, TR>> @this)
    {
        public Validation<Func<T2, T3, T4, T5, T6, T7, TR>> Apply
            ( Validation<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, T8, TR>(Validation<Func<T1, T2, T3, T4, T5, T6, T7, T8, TR>> @this)
    {
        public Validation<Func<T2, T3, T4, T5, T6, T7, T8, TR>> Apply
            ( Validation<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR>(Validation<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TR>> @this)
    {
        public Validation<Func<T2, T3, T4, T5, T6, T7, T8, T9, TR>> Apply
            ( Validation<T1> arg)
            => Apply(@this.Map(FunctionalExtensions.CurryFirst), arg);
    }

    extension<TR>(Validation<TR> @this)
    {
        public Validation<TRr> Map<TRr>
            ( Func<TR, TRr> f)
            => @this.Match(
                invalid: Invalid<TRr>,
                valid: t => Valid(f(t)));
    }

    extension<T1>(Validation<T1> @this)
    {
        public Validation<Func<T2, TR>> Map<T2, TR>(Func<T1, T2, TR> func)
            => @this.Map(func.Curry());
    }

    extension<TR>(Validation<TR> @this)
    {
        public Validation<Unit> ForEach
            ( Action<TR> act)
            => Map(@this, act.ToFunc());
    }

    extension<T>(Validation<T> @this)
    {
        public Validation<T> Do
            ( Action<T> action)
        {
            @this.ForEach(action);
            return @this;
        }
    }

    extension<T>(Validation<T> val)
    {
        public Validation<TR> Bind<TR>
            ( Func<T, Validation<TR>> f)
            => val.Match(
                invalid: Invalid<TR>,
                valid: f);
    }

    extension<T>(Validation<T> @this)
    {
        public Validation<TR> Select<TR>(Func<T, TR> map) => @this.Map(map);
    }

    extension<T>(Validation<T> @this)
    {
        public Validation<TRr> SelectMany<TR, TRr>(Func<T, Validation<TR>> bind, Func<T, TR, TRr> project)
            => @this.Match(
                invalid: Invalid<TRr>,
                valid: t => bind(t).Match(
                    invalid: Invalid<TRr>,
                    valid: r => Valid(project(t, r))));
    }
}
