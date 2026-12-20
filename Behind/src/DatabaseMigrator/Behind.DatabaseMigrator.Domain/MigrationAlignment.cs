using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.DatabaseMigrator.Domain;

public sealed record MigrationAlignment(string SourceMigration, string TargetMigration)
{
    public static Option<MigrationAlignment> Plan(
        IReadOnlyList<string> sourceMigrations,
        IReadOnlyList<string> sourceHistory,
        IReadOnlyList<string> targetMigrations,
        IReadOnlyList<string> targetHistory,
        IReadOnlyDictionary<string, string> equivalents)
    {
        if (sourceHistory.Count == 0
            || sourceMigrations.Distinct(StringComparer.Ordinal).Count() != sourceMigrations.Count
            || targetMigrations.Distinct(StringComparer.Ordinal).Count() != targetMigrations.Count
            || !sourceHistory.SequenceEqual(sourceMigrations.Take(sourceHistory.Count), StringComparer.Ordinal)
            || !targetHistory.SequenceEqual(targetMigrations.Take(targetHistory.Count), StringComparer.Ordinal))
        {
            return None;
        }

        var source = sourceHistory[^1];
        var target = targetMigrations.Contains(source, StringComparer.Ordinal)
            ? source
            : equivalents.GetValueOrDefault(source);
        if (target is null)
        {
            return None;
        }

        var targetIndex = targetMigrations.ToList().FindIndex(migration =>
            string.Equals(migration, target, StringComparison.Ordinal));
        if (targetIndex < 0 || targetHistory.Count > targetIndex + 1)
        {
            return None;
        }

        return Some(new MigrationAlignment(source, target));
    }
}
