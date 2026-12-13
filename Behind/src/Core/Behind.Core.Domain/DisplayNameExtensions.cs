using Behind.Common;

namespace Behind.Core.Domain;

public static class DisplayNameExtensions
{
    public const int MaxLength = 500;

    extension(Option<string> displayName)
    {
        public string ToDisplayName() => displayName.Map(value => value.Trim()).GetOrElse(string.Empty);
    }
}
