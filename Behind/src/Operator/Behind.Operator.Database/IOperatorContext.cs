using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.Database;

public interface IOperatorContext : IModuleContext
{
    DbSet<OperatorGraphRecord> OperatorGraphs { get; }
    DbSet<OperatorRunRecord> OperatorRuns { get; }
}
