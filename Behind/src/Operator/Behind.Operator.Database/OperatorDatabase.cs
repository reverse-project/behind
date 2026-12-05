using Behind.Common.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database.Aggregates;

namespace Behind.Operator.Database;

public static class OperatorDatabase
{
    public static ModuleDescriptor Module { get; } = new(OperatorModuleNames.Key, OperatorModuleNames.Name)
    {
        Database = new ModuleDatabase(typeof(OperatorGraphRecordConfiguration).Assembly)
        {
            SoftDeletedEntities = [typeof(OperatorGraphRecord), typeof(OperatorRunRecord)],
            ReadOnlyEntities = [nameof(OperatorGraphRecord), nameof(OperatorRunRecord)]
        }
    };
}
