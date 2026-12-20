using Behind.Sport.Database;

namespace Behind.Sport.WebApi.Endpoints;

public static class SportResponseExtensions
{
    extension(DisciplineListing row)
    {
        public DisciplineListingResponse ToResponse() =>
            new(row.Id, row.Name, row.Slug, row.IsDeleted);
    }

    extension(PositionListing row)
    {
        public PositionListingResponse ToResponse() =>
            new(row.Id, row.DisciplineId, row.DisciplineName, row.Name, row.Abbreviation, row.SortOrder, row.IsDeleted);
    }

    extension(StatTypeListing row)
    {
        public StatTypeListingResponse ToResponse() =>
            new(
                row.Id,
                row.DisciplineId,
                row.DisciplineName,
                row.Name,
                row.Abbreviation,
                row.Scope,
                row.HigherIsBetter,
                row.IsDeleted);
    }

    extension(SeasonListing row)
    {
        public SeasonListingResponse ToResponse() =>
            new(
                row.Id,
                row.DisciplineId,
                row.DisciplineName,
                row.Name,
                row.StartsOn,
                row.EndsOn,
                row.IsDeleted);
    }

    extension(TeamListing row)
    {
        public TeamListingResponse ToResponse() =>
            new(
                row.Id,
                row.DisciplineId,
                row.DisciplineName,
                row.Name,
                row.ShortName,
                row.City,
                row.Country,
                row.FoundedYear,
                row.Description,
                row.LogoId,
                row.IsDeleted);
    }

    extension(PlayerListing row)
    {
        public PlayerListingResponse ToResponse() =>
            new(
                row.Id,
                row.DisciplineId,
                row.DisciplineName,
                row.FirstName,
                row.LastName,
                row.BirthDate,
                row.Age,
                row.Nationality,
                row.PositionId,
                row.PositionName,
                row.HeightCm,
                row.WeightKg,
                row.DominantSide,
                row.Biography,
                row.TeamId,
                row.TeamName,
                row.PictureUrl,
                row.IsDeleted);

        public PlayerPublicListingResponse ToPublicResponse() =>
            PlayerPublicListing.From(row).ToResponse();
    }

    extension(PlayerPublicListing row)
    {
        public PlayerPublicListingResponse ToResponse() =>
            new(
                row.Id,
                row.DisciplineId,
                row.DisciplineName,
                row.FirstName,
                row.LastName,
                row.Age,
                row.Nationality,
                row.PositionId,
                row.PositionName,
                row.HeightCm,
                row.WeightKg,
                row.DominantSide,
                row.Biography,
                row.TeamId,
                row.TeamName,
                row.PictureUrl,
                row.IsDeleted);
    }

    extension(PlayerSeasonListing row)
    {
        public PlayerSeasonListingResponse ToResponse() =>
            new(
                row.Id,
                row.PlayerId,
                row.PlayerName,
                row.PlayerFirstName,
                row.PlayerLastName,
                row.PositionId,
                row.PositionName,
                row.SeasonId,
                row.SeasonName,
                row.TeamId,
                row.TeamName,
                row.ShirtNumber,
                row.PictureId,
                row.IsDeleted);
    }

    extension(StatListing row)
    {
        public StatListingResponse ToResponse() =>
            new(
                row.Id,
                row.SeasonId,
                row.SeasonName,
                row.StatTypeId,
                row.StatTypeName,
                row.StatTypeAbbreviation,
                row.Scope,
                row.SubjectId,
                row.SubjectName,
                row.SubjectFirstName,
                row.SubjectLastName,
                row.Value,
                row.IsDeleted);
    }

    extension(SeasonRef row)
    {
        public SeasonRefResponse ToResponse() =>
            new(row.Id, row.Name, row.StartsOn, row.EndsOn);
    }

    extension(TeamSeason row)
    {
        public TeamSeasonResponse ToResponse() =>
            new(row.Season.ToResponse(), row.Players.Select(player => player.ToResponse()).ToArray(), row.Stats.Select(stat => stat.ToResponse()).ToArray());
    }

    extension(TeamDetail row)
    {
        public TeamDetailResponse ToResponse() =>
            new(row.Team.ToResponse(), row.Seasons.Select(season => season.ToResponse()).ToArray());
    }

    extension(PlayerSeasonDetail row)
    {
        public PlayerSeasonDetailResponse ToResponse() =>
            new(
                row.Season.ToResponse(),
                row.Membership is { } membership ? membership.ToResponse() : null,
                row.Stats.Select(stat => stat.ToResponse()).ToArray());
    }

    extension(PlayerDetail row)
    {
        public PlayerDetailResponse ToResponse() =>
            new(
                row.Player.ToResponse(),
                row.Seasons.Select(season => season.ToResponse()).ToArray());
    }

    extension(SeasonTeam row)
    {
        public SeasonTeamResponse ToResponse() =>
            new(row.Id, row.Name, row.LogoUrl, row.PlayerCount);
    }

    extension(SeasonDetail row)
    {
        public SeasonDetailResponse ToResponse() =>
            new(row.Season.ToResponse(), row.Teams.Select(team => team.ToResponse()).ToArray());
    }

    extension(DisciplineDetail row)
    {
        public DisciplineDetailResponse ToResponse() =>
            new(
                row.Discipline.ToResponse(),
                row.Positions.Select(position => position.ToResponse()).ToArray(),
                row.StatTypes.Select(statType => statType.ToResponse()).ToArray(),
                row.Seasons.Select(season => season.ToResponse()).ToArray());
    }

    extension(LeaderboardEntry row)
    {
        public LeaderboardEntryResponse ToResponse() =>
            new(
                row.Rank,
                row.SubjectId,
                row.SubjectName,
                row.SubjectFirstName,
                row.SubjectLastName,
                row.Scope,
                row.TeamId,
                row.TeamName,
                row.PictureUrl,
                row.LogoUrl,
                row.Value);
    }

    extension(Leaderboard row)
    {
        public LeaderboardResponse ToResponse() =>
            new(
                row.Season.ToResponse(),
                row.StatType.ToResponse(),
                row.Entries.Select(entry => entry.ToResponse()).ToArray());
    }

    extension(SeasonLeaderboards row)
    {
        public SeasonLeaderboardsResponse ToResponse() =>
            new(
                row.Season.ToResponse(),
                row.Boards.Select(board => board.ToResponse()).ToArray());
    }
}
