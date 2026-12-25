using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CommonDatabase;

public sealed class ContentLocaleExtensionsTests
{
    private static readonly Guid Parent = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Child = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid Image = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static string Key<T>(Guid id) => $"{typeof(T).Name}:{id}";

    [Fact]
    public async Task ApplyingLocalesSkipsUnmappedKeylessAndNonGuidEntitiesAndDeduplicatesTypes()
    {
        await using var context = new LocaleContext();
        await context.Database.EnsureCreatedAsync();
        context.Add(new Page { Id = Parent, Version = 1 });
        await context.SaveChangesAsync();
        context.HiddenLocaleContentKeys = [Key<Page>(Parent)];

        Assert.Equal(new[] { typeof(Page), typeof(VfsFile) }.OrderBy(type => type.Name),
            context.LocalizedContentTypes.OrderBy(type => type.Name));
        Assert.Empty(await context.Set<Page>().ToArrayAsync());
        Assert.True(await context.ContentItemExists(typeof(Page), Parent));
        Assert.False(await context.ContentItemExists(typeof(Page), Child));
        context.IncludeAllContentLocales = true;
        Assert.Single(await context.Set<Page>().ToArrayAsync());
        Assert.Equal(nameof(Page.Id), context.ContentKeyProperty(typeof(Page)));
    }

    [Fact]
    public async Task SlugConflictWithoutLocaleStoreReturnsFalseEvenForDuplicateSlugs()
    {
        await using var context = new LocaleContext();
        await context.Database.EnsureCreatedAsync();
        context.AddRange(new Page { Id = Parent, Version = 1, Slug = "same" },
            new Page { Id = Child, Version = 1, Slug = "same" });
        await context.SaveChangesAsync();

        Assert.False(await context.HasContentLocaleSlugConflict(typeof(Page), Parent, Some("en-US")));
        Assert.False(await context.HasContentLocaleSlugConflict(typeof(Unmapped), Parent, None));
    }

    [Fact]
    public async Task ResolutionUsesLatestLinksIgnoresUnknownAssignmentsAndInheritsThroughNeutralChildren()
    {
        await using var context = new LocaleContext();
        await context.Database.EnsureCreatedAsync();
        context.AddRange(
            new Page { Id = Parent, Version = 1 },
            new Page { Id = Child, Version = 1, ParentId = Parent, ImageId = Image },
            new Page { Id = Child, Version = 2, ParentId = null, ImageId = Guid.Empty },
            new VfsFile { Id = Image, Version = 1 });
        await context.SaveChangesAsync();
        ContentLocaleItem[] assignments =
        [
            new(nameof(Page), Parent, "hu-HU"),
            new(nameof(Page), Child, null),
            new(nameof(Page), Image, "hu-HU"),
            new(nameof(Unmapped), Parent, "hu-HU")
        ];

        var scope = await context.ResolveContentLocales(assignments, "en-US");

        Assert.Equal(new[] { Key<Page>(Parent) }, scope.HiddenKeys);
        Assert.Null(scope.EffectiveLocales[Key<Page>(Child)]);
        Assert.Null(scope.EffectiveLocales[Key<VfsFile>(Image)]);
        Assert.Equal(3, scope.EffectiveLocales.Count);
        Assert.Equal(scope.HiddenKeys, await context.HiddenForContentLocale(assignments, "en-US"));
    }

    [Fact]
    public async Task CyclicParentsAndNullableMediaInheritOnceWithoutOverwritingExplicitLocale()
    {
        await using var context = new LocaleContext();
        await context.Database.EnsureCreatedAsync();
        context.AddRange(
            new Page { Id = Parent, Version = 1, ParentId = Child },
            new Page { Id = Child, Version = 1, ParentId = Parent, ThumbnailId = Image },
            new VfsFile { Id = Image, Version = 1 });
        await context.SaveChangesAsync();

        var scope = await context.ResolveContentLocales(
            [new(nameof(Page), Parent, "hu-HU"), new(nameof(Page), Child, "en-US")], "en-US");

        Assert.Equal("hu-HU", scope.EffectiveLocales[Key<Page>(Parent)]);
        Assert.Equal("en-US", scope.EffectiveLocales[Key<Page>(Child)]);
        Assert.Equal("en-US", scope.EffectiveLocales[Key<VfsFile>(Image)]);
        Assert.Equal(new[] { Key<Page>(Parent), Key<Page>(Child), Key<VfsFile>(Image) }.Order(),
            scope.HiddenKeys.Order());
    }

    [Fact]
    public async Task NonNullableMediaInheritsParentLocaleAndMatchingLocaleKeepsGraphVisible()
    {
        await using var context = new LocaleContext();
        await context.Database.EnsureCreatedAsync();
        context.AddRange(new Page { Id = Parent, Version = 1, ImageId = Image },
            new VfsFile { Id = Image, Version = 1 });
        await context.SaveChangesAsync();

        var scope = await context.ResolveContentLocales([new(nameof(Page), Parent, "hu-HU")], "hu-HU");

        Assert.Empty(scope.HiddenKeys);
        Assert.Equal("hu-HU", scope.EffectiveLocales[Key<VfsFile>(Image)]);
    }

    [Fact]
    public async Task NeutralChildAndFileInheritParentLocale()
    {
        await using var context = new LocaleContext();
        await context.Database.EnsureCreatedAsync();
        context.AddRange(
            new Page { Id = Parent, Version = 1 },
            new Page { Id = Child, Version = 1, ParentId = Parent },
            new VfsFile { Id = Image, Version = 1, ParentId = Child });
        await context.SaveChangesAsync();

        var scope = await context.ResolveContentLocales(
            [new(nameof(Page), Parent, "hu-HU"), new(nameof(Page), Child, null)], "hu-HU");

        Assert.Empty(scope.HiddenKeys);
        Assert.Equal("hu-HU", scope.EffectiveLocales[Key<Page>(Child)]);
        Assert.Equal("hu-HU", scope.EffectiveLocales[Key<VfsFile>(Image)]);
    }

    [Theory]
    [InlineData("Page")]
    [InlineData("Pages")]
    public async Task FileOwnerTypeDisambiguatesParentsWithTheSameId(string ownerType)
    {
        await using var context = new LocaleContext();
        await context.Database.EnsureCreatedAsync();
        context.AddRange(
            new Page { Id = Parent, Version = 1 },
            new VfsFile { Id = Parent, Version = 1 },
            new VfsFile { Id = Image, Version = 1, ParentId = Parent, Type = ownerType });
        await context.SaveChangesAsync();

        var scope = await context.ResolveContentLocales(
            [new(nameof(Page), Parent, "hu-HU"), new(nameof(VfsFile), Parent, "en-US")], "en-US");

        Assert.Equal("hu-HU", scope.EffectiveLocales[Key<VfsFile>(Image)]);
        Assert.Contains(Key<VfsFile>(Image), scope.HiddenKeys);
        Assert.DoesNotContain(Key<VfsFile>(Parent), scope.HiddenKeys);
    }

    [Fact]
    public async Task UnrecognizedFileOwnerFallsBackToTheAvailableParent()
    {
        await using var context = new LocaleContext();
        await context.Database.EnsureCreatedAsync();
        context.AddRange(
            new Page { Id = Parent, Version = 1 },
            new VfsFile { Id = Image, Version = 1, ParentId = Parent, Type = "Unknown" });
        await context.SaveChangesAsync();

        var scope = await context.ResolveContentLocales([new(nameof(Page), Parent, "hu-HU")], "en-US");

        Assert.Equal("hu-HU", scope.EffectiveLocales[Key<VfsFile>(Image)]);
        Assert.Contains(Key<VfsFile>(Image), scope.HiddenKeys);
    }

    private sealed class LocaleContext : DbContext, IContentLocaleContext
    {
        public bool IncludeAllContentLocales { get; set; }
        public string[] HiddenLocaleContentKeys { get; set; } = [];

        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite("Data Source=:memory:");

        protected override void OnModelCreating(ModelBuilder builder)
        {
            builder.HasAnnotation("Behind:AgeRestrictionParents", new[] { "ParentId" });
            builder.Entity<Page>().HasKey(page => new { page.Id, page.Version });
            builder.Entity<VfsFile>().HasKey(file => new { file.Id, file.Version });
            builder.Entity<NonGuid>().HasKey(row => row.Id);
            builder.Entity<Keyless>().HasNoKey();
            builder.ApplyContentLocales(this,
                [typeof(Page), typeof(Page), typeof(VfsFile), typeof(NonGuid), typeof(Keyless), typeof(Unmapped)]);
        }

        public LocaleContext() => Database.OpenConnection();
    }

    private sealed class Page
    {
        public Guid Id { get; set; }
        public long Version { get; set; }
        public Guid? ParentId { get; set; }
        public Guid ImageId { get; set; }
        public Guid? ThumbnailId { get; set; }
        public string Slug { get; set; } = "";
    }

    private sealed class VfsFile
    {
        public Guid Id { get; set; }
        public long Version { get; set; }
        public Guid? ParentId { get; set; }
        public string? Type { get; set; }
    }

    private sealed class NonGuid { public int Id { get; set; } }
    private sealed class Keyless { public string Name { get; set; } = ""; }
    private sealed class Unmapped;
}
