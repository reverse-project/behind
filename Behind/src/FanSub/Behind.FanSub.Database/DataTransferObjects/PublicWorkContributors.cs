namespace Behind.FanSub.Database.DataTransferObjects;

public sealed record PublicWorkTeam(Guid Id, string Name, string ShortCode);
public sealed record PublicWorkCredit(string PersonName, string Position, Guid? AccountId);
public sealed record PublicWorkContributors(
    IReadOnlyList<PublicWorkTeam> Teams,
    IReadOnlyList<PublicWorkCredit> Credits);
