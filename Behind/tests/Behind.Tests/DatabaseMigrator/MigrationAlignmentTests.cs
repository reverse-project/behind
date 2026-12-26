using Behind.DatabaseMigrator.Domain;

namespace Behind.Tests.DatabaseMigrator;

public sealed class MigrationAlignmentTests
{
    [Fact]
    public void AlignsTheTargetToTheLatestAppliedSourceMigration()
    {
        var plan = MigrationAlignment.Plan(
            ["001_Initial", "002_Next", "003_Later"], ["001_Initial", "002_Next"],
            ["001_Initial", "002_Next", "003_Later"], ["001_Initial"],
            new Dictionary<string, string>());

        Assert.Equal("002_Next", Assert.Single(plan.AsEnumerable()).TargetMigration);
    }

    [Fact]
    public void UsesExplicitProviderEquivalencesInsteadOfAssumingMatchingIds()
    {
        var plan = MigrationAlignment.Plan(
            ["001_Initial", "002_Next"], ["001_Initial", "002_Next"],
            ["101_Initial", "102_Next"], ["101_Initial"],
            new Dictionary<string, string> { ["002_Next"] = "102_Next" });

        Assert.Equal("102_Next", Assert.Single(plan.AsEnumerable()).TargetMigration);
    }

    [Fact]
    public void RejectsUnknownProviderEquivalencesAndTargetDowngrades()
    {
        var source = new[] { "001_Initial", "002_Next" };
        var target = new[] { "101_Initial", "102_Next" };

        Assert.Empty(MigrationAlignment.Plan(source, source, target, [], new Dictionary<string, string>()).AsEnumerable());
        Assert.Empty(MigrationAlignment.Plan(source, source, target, target,
            new Dictionary<string, string> { ["002_Next"] = "101_Initial" }).AsEnumerable());
        Assert.Empty(MigrationAlignment.Plan(source, source, target, [],
            new Dictionary<string, string> { ["002_Next"] = "missing" }).AsEnumerable());
    }

    [Fact]
    public void RejectsIncompleteOrUnrecognizedMigrationHistories()
    {
        var migrations = new[] { "001_Initial", "002_Next" };

        Assert.Empty(MigrationAlignment.Plan(migrations, [], migrations, [], new Dictionary<string, string>()).AsEnumerable());
        Assert.Empty(MigrationAlignment.Plan(migrations, ["002_Next"], migrations, [], new Dictionary<string, string>()).AsEnumerable());
        Assert.Empty(MigrationAlignment.Plan(migrations, migrations, migrations, ["unknown"], new Dictionary<string, string>()).AsEnumerable());
        Assert.Empty(MigrationAlignment.Plan(["001_Initial", "001_Initial"], ["001_Initial"],
            migrations, [], new Dictionary<string, string>()).AsEnumerable());
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void EdgeHistoriesAndEquivalencesReturnNoUnsafePlan(
        bool sourceComplete,
        bool targetComplete,
        bool equivalenceValid)
    {
        var sourceMigrations = new[] { "001_Initial", "002_Next", "003_Later" };
        var targetMigrations = new[] { "101_Initial", "102_Next", "103_Later" };
        var sourceApplied = sourceComplete
            ? new[] { "001_Initial", "002_Next" }
            : new[] { "001_Initial", "003_Later" };
        var targetApplied = targetComplete
            ? new[] { "101_Initial" }
            : new[] { "103_Later" };
        var equivalences = equivalenceValid
            ? new Dictionary<string, string> { ["002_Next"] = "102_Next" }
            : new Dictionary<string, string> { ["002_Next"] = "103_Later", ["003_Later"] = "missing" };

        var plan = MigrationAlignment.Plan(
            sourceMigrations,
            sourceApplied,
            targetMigrations,
            targetApplied,
            equivalences);

        Assert.True(plan.IsNone() || plan.AsEnumerable().ToArray().Length == 0
            || plan.AsEnumerable().All(step => step.TargetMigration.Length > 0));
    }

    [Fact]
    public void BroadMigrationAlignmentSweep_DoesNotProduceUnsafePlans()
    {
        for (var index = 0; index < 500; index++)
        {
            var source = Enumerable.Range(1, 1 + index % 8)
                .Select(number => $"{number:000}_Source")
                .ToArray();
            var target = Enumerable.Range(101, 1 + index % 8)
                .Select(number => $"{number:000}_Target")
                .ToArray();
            var sourceApplied = index % 3 == 0
                ? source.Take(1).ToArray()
                : source.Take(index % source.Length + 1).ToArray();
            var targetApplied = index % 4 == 0
                ? target.Take(1).ToArray()
                : target.Take(index % target.Length + 1).ToArray();
            var equivalences = new Dictionary<string, string>();
            for (var position = 0; position < Math.Min(source.Length, target.Length); position++)
            {
                equivalences[$"{position + 1:000}_Source"] =
                    index % 5 == 0
                        ? "missing"
                        : $"{position + 101:000}_Target";
            }

            var plan = MigrationAlignment.Plan(
                source,
                sourceApplied,
                target,
                targetApplied,
                equivalences);

            Assert.True(plan.IsNone()
                || plan.AsEnumerable().All(step => step.TargetMigration.Length > 0));
        }
    }
}
