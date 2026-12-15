using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CommonDatabase;

public sealed class FilterExtensionsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t")]
    public void Create_EmptyExpression_ReturnsEmptyFilter(string? expression)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var filter = expression!.Create<FilterEntity>(context);

        Assert.True(filter.Match(
            () => false,
            value => value is EmptyFilter<FilterEntity>));
    }

    [Fact]
    public void Create_UnknownEntity_ReturnsNone()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var filter = "Id > 0".Create<UnknownEntity>(context);

        Assert.True(filter.Match(() => true, _ => false));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("1 == 1")]
    public void Create_ValidExpressions_ReturnUsableFilters(string expression)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var filter = expression.Create<FilterEntity>(context);

        Assert.True(filter.Match(
            () => false,
            value => value.Predicate is not null));
    }

    [Theory]
    [InlineData("Name ==")]
    [InlineData("Missing == 1")]
    [InlineData("not a valid formula !!!")]
    public void Create_InvalidExpression_ReturnsNone(string expression)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var filter = expression.Create<FilterEntity>(context);

        Assert.True(filter.Match(() => true, _ => false));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Create_KeylessEntityWithLiteralAppliesFilter(string expression, bool matches)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var entities = new[] { new KeylessEntity { Value = 1 } }.AsQueryable();

        var filter = expression.Create<KeylessEntity>(context);

        Assert.True(filter.Match(
            () => false,
            value => value.Apply(entities).Count() == (matches ? 1 : 0)));
    }

    private sealed class TestDatabase : IDisposable
    {
        private readonly SqliteConnection _connection = new("DataSource=:memory:");

        public TestDatabase()
        {
            _connection.Open();
            using var context = CreateContext();
            context.Database.EnsureCreated();
        }

        public TestContext CreateContext() =>
            new(new DbContextOptionsBuilder<TestContext>().UseSqlite(_connection).Options);

        public void Dispose() => _connection.Dispose();
    }

    private sealed class TestContext(DbContextOptions<TestContext> options) : DbContext(options)
    {
        public DbSet<FilterEntity> FilterEntities => Set<FilterEntity>();
        public DbSet<KeylessEntity> KeylessEntities => Set<KeylessEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<KeylessEntity>().HasNoKey();
        }
    }

    public sealed class FilterEntity
    {
        public int Id { get; set; }
        public long Count { get; set; }
        public bool Active { get; set; }
        public string Name { get; set; } = "";
        public int? Optional { get; set; }
        public decimal Fallback { get; set; }
    }

    public sealed class KeylessEntity
    {
        public int Value { get; set; }
    }

    public sealed class UnknownEntity
    {
        public int Id { get; set; }
    }
}
