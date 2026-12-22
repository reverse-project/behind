namespace Behind.FanSub.Database.DataTransferObjects;

public sealed record PublicCatalogFilterChoices(
    IReadOnlyList<string> Teams,
    IReadOnlyList<string> Genres,
    IReadOnlyList<PublicWorkTeam> TeamItems);
