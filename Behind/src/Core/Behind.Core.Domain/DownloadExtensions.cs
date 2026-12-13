using Behind.Common;

namespace Behind.Core.Domain;

public static class DownloadExtensions
{
    extension(Option<string> displayName)
    {
        public string ToDownloadDisplayName(string fallback)
        {
            var value = displayName.Map(text => text.Trim()).GetOrElse(string.Empty);

            return (value.Length == 0 ? fallback.Trim() : value).Shortened(Download.MaxDisplayNameLength);
        }
    }
}
