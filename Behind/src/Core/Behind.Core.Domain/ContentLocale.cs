using Behind.Common;

namespace Behind.Core.Domain;

public sealed record ContentLocale(string EntityType, string? Locale)
{
    public const string TypeName = nameof(ContentLocale);
}
