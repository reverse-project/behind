namespace Behind.Common;

public static class OptionNullableExtensions
{
    extension<T>(Option<T> option) where T : struct
    {
        public T? ToNullable() => option.Match(() => (T?)null, value => value);
    }
}

public static class OptionReferenceNullableExtensions
{
    extension<T>(Option<T> option) where T : class
    {
        public T? ToNullable() => option.Match(() => (T?)null, value => value);
    }
}
