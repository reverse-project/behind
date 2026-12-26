using Behind.Sport.Database;

namespace Behind.Sport.WebApi.Endpoints;

public static class SportRequestExtensions
{
    extension(DisciplineRequest request)
    {
        public DisciplineDraft ToDraft() => new(request.Name, request.Slug);
    }

    extension(PositionRequest request)
    {
        public PositionDraft ToDraft() =>
            new(request.DisciplineId, request.Name, request.Abbreviation, request.SortOrder);
    }

    extension(StatTypeRequest request)
    {
        public StatTypeDraft ToDraft() =>
            new(request.DisciplineId, request.Name, request.Abbreviation, request.Scope, request.HigherIsBetter);
    }

    extension(SeasonRequest request)
    {
        public SeasonDraft ToDraft() =>
            new(request.DisciplineId, request.Name, request.StartsOn, request.EndsOn);
    }

    extension(TeamRequest request)
    {
        public TeamDraft ToDraft() =>
            new(
                request.DisciplineId,
                request.Name,
                request.ShortName,
                request.City,
                request.Country,
                request.FoundedYear,
                request.Description,
                request.LogoId);
    }

    extension(PlayerRequest request)
    {
        public PlayerDraft ToDraft() =>
            new(
                request.DisciplineId,
                request.FirstName,
                request.LastName,
                request.BirthDate,
                request.Nationality,
                request.PositionId,
                request.HeightCm,
                request.WeightKg,
                request.DominantSide,
                request.Biography);
    }

    extension(PlayerSeasonRequest request)
    {
        public PlayerSeasonDraft ToDraft() =>
            new(request.PlayerId, request.SeasonId, request.TeamId, request.ShirtNumber, request.PictureId);
    }

    extension(StatRequest request)
    {
        public StatDraft ToDraft() =>
            new(request.SeasonId, request.StatTypeId, request.SubjectId, request.Value);
    }
}
