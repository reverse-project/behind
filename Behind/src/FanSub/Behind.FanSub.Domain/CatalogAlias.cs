namespace Behind.FanSub.Domain;

public enum CatalogAliasOwnerScope
{
    IntellectualProperty,
    Work
}

public sealed record CatalogAlias(string Name)
{
    public const string EntityType = nameof(CatalogAlias);
    public const int MaxNameLength = 200;
}
