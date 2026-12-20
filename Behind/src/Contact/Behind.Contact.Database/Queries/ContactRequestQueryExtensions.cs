using Behind.Common.Database;
using Behind.Contact.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Contact.Database;

public static class ContactRequestQueryExtensions
{
    public static IQueryable<ContactRequestRow> WithPersistenceDetails(this IQueryable<ContactRequest> requests) =>
        requests.Select(request => new ContactRequestRow(
            EF.Property<Guid>(request, VersionedColumns.Key),
            EF.Property<long>(request, VersionedColumns.Version),
            request,
            EF.Property<Guid>(request, "FormId"),
            EF.Property<Guid?>(request, "ReadBy")));
}
