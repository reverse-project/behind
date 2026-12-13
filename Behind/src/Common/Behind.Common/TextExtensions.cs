namespace Behind.Common;

public static class TextExtensions
{
    extension(Option<string> value)
    {
        public string ToRequiredText() => value.Map(text => text.Trim()).GetOrElse(string.Empty);

        public Option<string> ToOptionalText() =>
            value.Map(text => text.Trim())
                .Where(text => text.Length > 0);
    }
}
