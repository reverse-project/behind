namespace Behind.FanSub.Database.DataTransferObjects;

public sealed record PublicTeamStatistics(
    Guid TeamId,
    int ReleaseCount,
    int WorkCount,
    IReadOnlyList<string> Languages);
