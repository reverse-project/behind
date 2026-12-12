using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;

namespace Behind.Accounting.Database;

public sealed class AccountingAuditLabelSource(IAccountingContext context) : IAuditLabelSource
{
    public async Task<IReadOnlyList<AuditLabel>> LabelsAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted();
        var spaces = await context.FamilySpaces.OfKeys(ids)
            .Select(row => EF.Property<Guid>(row, VersionedColumns.Key)).Distinct().ToListAsync(cancellationToken);
        var assignments = await context.FamilyPermissions.OfKeys(ids)
            .Select(row => EF.Property<Guid>(row, VersionedColumns.Key)).Distinct().ToListAsync(cancellationToken);

        return [..spaces.Select(id => new AuditLabel(id, "Accounting space")),
            ..assignments.Select(id => new AuditLabel(id, "Accounting permission assignment"))];
    }
}
