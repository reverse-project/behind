using static Behind.Common.FunctionalExtensions;

namespace Behind.Common;

public static class SearchTermExtensions
{
    extension(Option<string> value)
    {
        public Option<string> ToSearchTerm(int maxLength)
        {
            var trimmed = value.Map(text => text.Trim()).GetOrElse(string.Empty);

            return trimmed.Length == 0 ? None : Some(trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed);
        }
    }
}
