using Behind.Common;

namespace Behind.Quotes.Domain;

public sealed record Quote(string Text, string Author)
{
    public const string EntityType = nameof(Quote);
    public const int MaxTextLength = 1_000;
    public const int MaxAuthorLength = 200;

}
