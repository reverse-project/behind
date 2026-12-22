namespace Behind.FanSub.Domain;

public sealed record ReleasePage(
    Guid ImageId,
    string FileName,
    int Position)
{
    public const string EntityType = nameof(ReleasePage);
}
