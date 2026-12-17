namespace Behind.Common;

public static class TryExtensions
{
    extension<T>(Try<T> @try)
    {
        public Exceptional<T> Run()
        {
            try { return @try(); }
            catch (Exception ex) { return ex; }
        }
    }
      
    extension<T>(Try<T> @try)
    {
        public Try<R> Map<R>
            ( Func<T, R> f)
            => ()
                => @try.Run()
                    .Match<Exceptional<R>>(
                        ex => ex,
                        t => f(t));
    }

    extension<T1>(Try<T1> @try)
    {
        public Try<Func<T2, R>> Map<T2, R>
            ( Func<T1, T2, R> func)
            => @try.Map(func.Curry());
    }

    extension<T>(Try<T> @try)
    {
        public Try<R> Bind<R>
            ( Func<T, Try<R>> f)
            => ()
                => @try.Run().Match(
                    exception: ex => ex,
                success: t => f(t).Run());
    }
      
    extension<T>(Try<T> @this)
    {
        public Try<R> Select<R>(Func<T, R> func) => @this.Map(func);
    }
      
    extension<T>(Try<T> @try)
    {
        public Try<RR> SelectMany<R, RR>
            ( Func<T, Try<R>> bind, Func<T, R, RR> project)
            => ()
                => @try.Run().Match(
                    ex => ex,
                    t => bind(t!).Run()
                        .Match<Exceptional<RR>>(
                            ex => ex,
                            r => project(t, r))
                );
    }
}
