using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CommonDatabase;

public sealed class SoftDeleteExtensionsTests
{
    [Fact]
    public async Task EntryDeletionLookupUsesLowercaseCompositeKeyAndForwardsCancellation()
    {
        await using var context = new DeletionContext();
        var id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var row = new CompositeRow { Tenant = "UPPER", Id = id };
        var entry = context.Entry(row);
        using var cancellation = new CancellationTokenSource();

        Assert.True(await entry.IsDeletedAsync(cancellation.Token));
        Assert.Equal(nameof(CompositeRow), context.LookedUpType);
        Assert.Equal($"upper:{id}", context.LookedUpKey);
        Assert.Equal(cancellation.Token, context.LookedUpCancellation);
    }

    [Fact]
    public void ApplyingSoftDeleteToKeylessEntityReportsUnsupportedModel()
    {
        using var context = new DeletionContext();
        var builder = new ModelBuilder();
        builder.Entity<KeylessRow>().HasNoKey();

        var exception = Assert.Throws<NotSupportedException>(() =>
            builder.ApplySoftDelete(context, (_, _, _) => false, typeof(KeylessRow)));

        Assert.Contains(nameof(KeylessRow), exception.Message);
        Assert.Contains("primary key", exception.Message);
    }

    [Fact]
    public void DeletionStateForUnmappedEntityReportsModelError()
    {
        using var context = new DeletionContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Array.Empty<UnmappedRow>().AsQueryable()
                .InDeletionState(context, (_, _, _) => false, DeletionState.Deleted));

        Assert.Contains(nameof(UnmappedRow), exception.Message);
        Assert.Contains("not part of the model", exception.Message);
    }

    private sealed class DeletionContext : DbContext, ISoftDeleteContext
    {
        public SoftDeleteSwitch SoftDelete { get; } = new();
        public EntityMarkRegistry HardDeletes { get; } = new();
        public EntityMarkRegistry Restores { get; } = new();
        public string? LookedUpType { get; private set; }
        public string? LookedUpKey { get; private set; }
        public CancellationToken LookedUpCancellation { get; private set; }

        public Task<bool> IsDeletedAsync(string entityName, string entityKey, CancellationToken cancellationToken = default)
        {
            LookedUpType = entityName;
            LookedUpKey = entityKey;
            LookedUpCancellation = cancellationToken;
            return Task.FromResult(true);
        }

        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite("Data Source=:memory:");
        protected override void OnModelCreating(ModelBuilder builder) =>
            builder.Entity<CompositeRow>().HasKey(row => new { row.Tenant, row.Id });
    }

    private sealed class CompositeRow
    {
        public string Tenant { get; set; } = "";
        public Guid Id { get; set; }
    }

    private sealed class KeylessRow { public string Name { get; set; } = ""; }
    private sealed class UnmappedRow;
}
