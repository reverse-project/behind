namespace Behind.FanSub.Domain;

public sealed record ReleaseArchiveRecord(Guid FileId, string ManifestJson)
{
    public const string EntityType = nameof(ReleaseArchiveRecord);
    public const int MaxManifestJsonLength = 1_000_000;
}
