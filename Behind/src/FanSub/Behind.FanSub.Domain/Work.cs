using System.Collections.Immutable;
using Behind.Common;

namespace Behind.FanSub.Domain;

public enum WorkStatus
{
    Active,
    Closed,
    Planned,
    Rejected
}

public sealed record WorkTranslationProgress(
    string Locale,
    Option<int> CompletedUnits,
    Option<int> TotalUnits,
    Option<int> CompletedGroups,
    Option<int> TotalGroups);

public sealed record Work(
    string Name,
    string Description,
    WorkKind Kind)
{
    public WorkStatus Status { get; init; } = WorkStatus.Active;
    public ImmutableArray<WorkTranslationProgress> TranslationProgress { get; init; } = [];
    public const string EntityType = nameof(Work);
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 8_000;
}
