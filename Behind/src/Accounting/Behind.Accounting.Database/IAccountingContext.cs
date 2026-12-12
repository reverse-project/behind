using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;

namespace Behind.Accounting.Database;

public interface IAccountingContext : IModuleContext
{
    DbSet<FamilySpaceRow> FamilySpaces { get; }
    DbSet<FamilyPermissionRow> FamilyPermissions { get; }
}
