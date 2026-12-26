namespace Behind.FanSub.Domain;

public sealed record ReleaseChecklistItem(
    string Text,
    string Locale,
    bool Completed)
{
    public const string EntityType = nameof(ReleaseChecklistItem);
    public const int MaxTextLength = 500;
    public const int MaxLocaleLength = 16;
}
