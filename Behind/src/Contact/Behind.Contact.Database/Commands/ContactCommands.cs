using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Contact.Common;
using Microsoft.EntityFrameworkCore;
using Behind.Contact.Domain;

namespace Behind.Contact.Database.Commands;

public sealed class ContactFormCommands(IContactContext context) : VersionedCommands<ContactForm, ContactForm>(context)
{
    protected override ContactForm Build(ContactForm draft) => draft;

    public async Task<VersionedSaveResult> UpdateExpected(Guid key, long version, ContactForm draft, CancellationToken cancellationToken)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var latest = await context.ContactForms.LatestVersionAsync(key, cancellationToken);
        if (latest == 0)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (latest != version)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        var id = new VersionedKey<Guid>(key, version + 1);
        await context.ContactForms.AddAsync(draft, cancellationToken);
        context.Context.Entry(draft).StampVersionedKey(key, id.Version);
        if (context.Context is IContentLocaleStore { ContentLocaleSpecified: true } locales)
        {
            await locales.StageContentLocale(nameof(ContactForm), key, locales.SelectedContentLocale, cancellationToken);
        }
        await context.Context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(id);
    }
}

public sealed class ContactRequestCommands(IContactContext context, IModuleNotifications notifications) : VersionedCommands<ContactRequest, ContactRequest>(context)
{
    protected override ContactRequest Build(ContactRequest draft) => draft;

    public Task<VersionedSaveResult> Create(Guid formId, ContactRequest draft, CancellationToken cancellationToken = default) =>
        Create(formId, draft, null, cancellationToken);

    public async Task<VersionedSaveResult> Create(
        Guid formId,
        ContactRequest draft,
        Guid? readBy,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        const string savepoint = "contact_request_create";
        await transaction.CreateSavepointAsync(savepoint, cancellationToken);
        var tracked = context.Context.ChangeTracker.Entries()
            .Select(entry => entry.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
        try
        {
            var id = new VersionedKey<Guid>(Guid.CreateVersion7(), 1);
            await context.ContactRequests.AddAsync(draft, cancellationToken);
            var entry = context.Context.Entry(draft);
            entry.StampVersionedKey(id.Key, id.Version);
            entry.Property<Guid>("FormId").CurrentValue = formId;
            entry.Property<Guid?>("ReadBy").CurrentValue = readBy;
            try
            {
                await context.Context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackToSavepointAsync(savepoint);
                context.Context.ChangeTracker.Clear();
                return new VersionedSaveResult.VersionConflict();
            }
            await Saved(id, draft, cancellationToken);
            await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new VersionedSaveResult.Saved(id);
        }
        catch
        {
            await transaction.RollbackToSavepointAsync(savepoint);
            foreach (var entry in context.Context.ChangeTracker.Entries()
                         .Where(entry => !tracked.Contains(entry.Entity)).ToArray())
            {
                entry.State = EntityState.Detached;
            }
            throw;
        }
    }

    protected override async Task Saved(VersionedKey<Guid> id, ContactRequest draft, CancellationToken cancellationToken)
    {
        if (id.Version == 1)
        {
            await notifications.Raise(new ModuleNotification(
                ContactModuleNames.Key, $"contact-request:{id.Key}", "notifications.contactRequest",
                "#/administration/contact", Behind.Common.FunctionalExtensions.None,
                Behind.Common.FunctionalExtensions.Some(ContactModuleNames.ReadGrant)), cancellationToken);
        }
    }

    public async Task SaveExpected(
        Guid key,
        long version,
        ContactRequest draft,
        Guid? readBy,
        bool updateReadBy,
        CancellationToken cancellationToken)
    {
        var latest = await context.ContactRequests.LatestOf(context.ContactRequests).OfKey(key)
            .Select(request => new
            {
                FormId = EF.Property<Guid>(request, "FormId"),
                ReadBy = EF.Property<Guid?>(request, "ReadBy")
            })
            .FirstAsync(cancellationToken);
        await context.ContactRequests.AddAsync(draft, cancellationToken);
        var entry = context.Context.Entry(draft);
        entry.StampVersionedKey(key, version + 1);
        entry.Property<Guid>("FormId").CurrentValue = latest.FormId;
        entry.Property<Guid?>("ReadBy").CurrentValue = updateReadBy ? readBy : latest.ReadBy;
        await context.Context.SaveChangesAsync(cancellationToken);
    }

    public async Task<HardDeleteResult> HardDeleteChecked(Guid key, CancellationToken cancellationToken)
    {
        if (!await context.Context.HasDeletedRowsAsync(context.ContactRequests.OfKey(key), cancellationToken))
        {
            return HardDeleteResult.NotFound;
        }
        await context.Context.MarkHardDeletedAsync(context.ContactRequests.OfKey(key), cancellationToken);
        await context.Context.SaveChangesAsync(cancellationToken);
        return HardDeleteResult.Deleted;
    }
}
