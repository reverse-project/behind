namespace Behind.FanSub.Database.Queries;

public sealed record FanSubProfileTeam(Guid Id, string Name, string ShortCode);

public sealed record FanSubProfileWork(Guid Id, string Name);

public sealed record FanSubProfileProperty(Guid Id, string Name, IReadOnlyList<FanSubProfileWork> Works);

public sealed record FanSubProfile(
    IReadOnlyList<FanSubProfileTeam> Teams,
    IReadOnlyList<FanSubProfileProperty> Properties);

public interface IFanSubProfileQueries
{
    Task<FanSubProfile> Find(Guid accountId, CancellationToken cancellationToken = default);
}
