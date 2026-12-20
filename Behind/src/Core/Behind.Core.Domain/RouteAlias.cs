namespace Behind.Core.Domain;

public sealed record RouteAlias(string Alias, string Target)
{
    public const string EntityType = nameof(RouteAlias);
    public const int MaxAliasLength = 100;
    public const int MaxTargetLength = 2_000;

}
