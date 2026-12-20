namespace Behind.Core.Domain;

public sealed record ChatMessage(string Text, bool IsAnonymous = false)
{
    public const int MaxTextLength = 1000;
    public static readonly TimeSpan EditWindow = TimeSpan.FromMinutes(5);
}
