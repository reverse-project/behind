using System.ComponentModel;
using System.Text.Json.Serialization;
using Behind.Common.Converters;
using Behind.Common.Option;

namespace Behind.Common
{
    using static FunctionalExtensions;

    public static partial class FunctionalExtensions
    {
        public static Option<T> Some<T>(T value) => new Some<T>(value);
        public static None None => None.Default;
    }

    [JsonConverter(typeof(OptionJsonConverterFactory))]
    public readonly struct Option<T> : IEquatable<None>, IEquatable<Option<T>>
    {
        public override bool Equals(object? obj)
        {
            return obj is Option<T> other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(_value, _isSome);
        }

        readonly T _value;
        readonly bool _isSome;
        bool IsNone => !_isSome;

        private Option(T value)
        {
            if (value == null)
            {
                throw new ArgumentNullException();
            }

            _isSome = true;
            _value = value;
        }

        public static implicit operator Option<T>(None _) => new();
        public static implicit operator Option<T>(Some<T> some) => new(some.Value);

        public static implicit operator Option<T>(T value) => value == null ? None : Some(value);

        public TR Match<TR>(Func<TR> none, Func<T, TR> some)
            => _isSome ? some(_value) : none();

        public IEnumerable<T> AsEnumerable()
        {
            if (_isSome)
            {
                yield return _value;
            }
        }

        public bool Equals(Option<T> other)
            => _isSome == other._isSome
               && (IsNone || _value?.Equals(other._value) == true);

        public bool Equals(None _) => IsNone;

        public static bool operator ==(Option<T> @this, Option<T> other) => @this.Equals(other);
        public static bool operator !=(Option<T> @this, Option<T> other) => !(@this == other);

        public override string ToString() => _isSome ? $"Some({_value})" : "None";
    }


    namespace Option
    {
        public record struct None
        {
            internal static readonly None Default = new None();
        }

        public struct Some<T>
        {
            internal T Value { get; }

            internal Some(T value)
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value)
                        , "Cannot wrap a null value in a 'Some'; use 'None' instead");
                }

                Value = value;
            }
        }
    }

}