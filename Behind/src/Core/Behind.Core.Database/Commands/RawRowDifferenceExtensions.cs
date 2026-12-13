using Behind.Common;
using Behind.Common.Database.Raw;
using Behind.Core.Domain;

namespace Behind.Core.Database.Commands;

internal static class RawRowDifferenceExtensions
{
    extension(RawTable table)
    {
        public IReadOnlyList<PropertyDifference> DifferencesBetween(RawRow before, RawRow after) =>
        [
            ..table.Columns
                .Where(column => !Equals(before.Values[column.Name], after.Values[column.Name]))
                .Select(column => new PropertyDifference(
                    column.Name,
                    column.Present(before.Values[column.Name]),
                    column.Present(after.Values[column.Name])))
        ];
    }
}
