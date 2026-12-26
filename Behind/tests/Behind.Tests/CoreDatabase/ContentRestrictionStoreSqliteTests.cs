using Behind.Core.Database.Auditing;

namespace Behind.Tests.CoreDatabase;

public sealed class ContentRestrictionStoreSqliteTests
{
    [Fact]
    public async Task CopiesDirectRestrictionsInsideFlattenedTransaction()
    {
        using var bed = new SportTestBed();
        await using var context = bed.Write();
        await ContentRestrictionStoreTestCases.Run(context, AuditActor.Autonomous);
    }
}
