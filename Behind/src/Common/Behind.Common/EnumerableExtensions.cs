using Unit = System.ValueTuple;
using System.Collections.Immutable;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common;

public static class EnumerableExtensions
{
    public static Func<T, IEnumerable<T>> Return<T>() => t => List(t);

    extension<T>(IEnumerable<T> source)
    {
        public IEnumerable<T> Append(params T[] ts) => source.Concat(ts);
    }

    extension<T>(IEnumerable<T> source)
    {
        IEnumerable<T> Prepend( T val)
        {
            yield return val;
            foreach (T t in source)
            {
                yield return t;
            }
        }
    }

    extension<T>(IEnumerable<T> source)
    {
        public Option<T> Find(Func<T, bool> predicate)
            => source.Where(predicate).Head();
    }

    extension<T>(IEnumerable<T> source)
    {
        public T FirstOr(T defaultValue)
            => source.Head().Match(
                () => defaultValue,
                t => t);
    }

    extension<T>(IEnumerable<T> ts)
    {
        public IEnumerable<Unit> ForEach
            ( Action<T> action)
            => ts.Map(action.ToFunc()).ToImmutableList();
    }

    extension<T>(IEnumerable<T> ts)
    {
        public IEnumerable<TR> Map_InTermsOfFold<TR>
            ( Func<T, TR> f)
            => ts.Aggregate(List<TR>()
                , (rs, t) => rs.Append(f(t)));
    }

    extension<T>(IEnumerable<T> @this)
    {
        IEnumerable<T> Where_InTermsOfFold
            ( Func<T, bool> predicate)
            => @this.Aggregate(List<T>()
                , (ts, t) => predicate(t) ? ts.Append(t) : ts);
    }

    extension<T>(IEnumerable<T> ts)
    {
        IEnumerable<TR> Bind_InTermsOfFold<TR>
            ( Func<T, IEnumerable<TR>> f)
            => ts.Aggregate(List<TR>()
                , (rs, t) => rs.Concat(f(t)));
    }

    extension<T>(IEnumerable<T> list)
    {
        public IEnumerable<TR> Map<TR>
            ( Func<T, TR> func)
            => list.Select(func);
    }

    extension<T>(IEnumerable<T> list)
    {
        public TR Match<TR>(Func<TR> empty, Func<T, IEnumerable<T>, TR> otherwise)
            => list.Head().Match(
                none: empty,
                some: head => otherwise(head, list.Skip(1)));
    }

    extension<T>(IEnumerable<T>? list)
    {
        public Option<T> Head()
        {
            if (list is null)
            {
                return None;
            }

            using var enumerator = list.GetEnumerator();
            return enumerator.MoveNext() ? Some(enumerator.Current) : None;
        }
    }
    extension<T1>(IEnumerable<T1> list)
    {
        public IEnumerable<Func<T2, TR>> Map<T2, TR>(Func<T1, T2, TR> func)
            => list.Map(func.Curry());
    }

    extension<T1>(IEnumerable<T1> opt)
    {
        public IEnumerable<Func<T2, Func<T3, TR>>>
            Map<T2, T3, TR>( Func<T1, T2, T3, TR> func)
            => opt.Map(func.Curry());
    }

    extension<T>(IEnumerable<T> list)
    {
        public IEnumerable<TR> Bind<TR>(Func<T, IEnumerable<TR>> func)
            => list.SelectMany(func);
    }

    extension<T>(IEnumerable<IEnumerable<T>> list)
    {
        public IEnumerable<T> Flatten()
            => list.SelectMany(x => x);
    }

    extension<T>(IEnumerable<T> list)
    {
        public IEnumerable<TR> Bind<TR>(Func<T, Option<TR>> func)
            => list.Bind(t => func(t).AsEnumerable());
    }

    extension<T>(IEnumerable<T> source)
    {
        public IEnumerable<TRr> SelectMany<TR, TRr>
        ( Func<T, Option<TR>> bind
            , Func<T, TR, TRr> project)
            => from t in source
                let opt = bind(t)
                where opt.IsSome()
                select project(t, opt.ValueUnsafe());
    }

    extension<T>(IEnumerable<T> @this)
    {
        IEnumerable<T> TakeWhile( Func<T, bool> pred)
        {
            foreach (var item in @this)
            {
                if (!pred(item))
                {
                    yield break;
                }

                yield return item;
            }
        }
    }

    extension<T>(IEnumerable<T> @this)
    {
        IEnumerable<T> DropWhile( Func<T, bool> pred)
        {
            bool clean = true;
            foreach (var item in @this)
            {
                if (!clean || !pred(item))
                {
                    yield return item;
                    clean = false;
                }
            }
        }
    }
}