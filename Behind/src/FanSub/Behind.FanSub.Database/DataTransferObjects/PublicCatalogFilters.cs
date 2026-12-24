using Behind.Common;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.DataTransferObjects;

public readonly record struct PublicCatalogFilters(
    Option<string> Team,
    Option<string> Genre,
    Option<WorkKind> Kind,
    Option<WorkStatus> Status,
    Option<Guid> TeamId = default);
