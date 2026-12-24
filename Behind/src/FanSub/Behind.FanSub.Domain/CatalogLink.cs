namespace Behind.FanSub.Domain;

public enum CatalogLinkOwnerScope
{
    IntellectualProperty = 0,
    Work = 1,
    WorkUnit = 2,
    WorkGroup = 3
}

public enum CatalogLinkKind
{
    ExternalReference = 0,
    Purchase = 1
}

public sealed record CatalogLink(CatalogLinkKind Kind, string Label, string Url)
{
    public const string EntityType = nameof(CatalogLink);
    public const int MaxLabelLength = 200;
    public const int MaxUrlLength = 2048;
}
