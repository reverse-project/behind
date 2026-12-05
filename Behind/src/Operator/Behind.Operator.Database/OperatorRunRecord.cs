using System.ComponentModel;
using Behind.Common;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;

namespace Behind.Operator.Database;

[TypeConverter(typeof(OperatorRunRecordTypeConverter))]
public sealed record OperatorRunRecord([property: Sensible] OperatorRun State)
{
    public VersionedKey<Guid> Id => State.Id;
}
