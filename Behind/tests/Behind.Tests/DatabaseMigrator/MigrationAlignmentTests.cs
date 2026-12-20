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
}
