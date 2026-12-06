using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.Database;

public interface IOperatorContext : IModuleContext
{
    DbSet<OperatorGraphRecord> OperatorGraphs { get; }
    DbSet<OperatorEntityRecord> OperatorEntities { get; }
    DbSet<OperatorRunRecord> OperatorRuns { get; }
    DbSet<OperatorDataKey> OperatorDataKeys { get; }
    DbSet<OperatorDataRecord> OperatorDataRecords { get; }
}
