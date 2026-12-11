using Behind.Accounting.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Accounting;

public class FamilySpaceTests
{
    [Fact]
    public void MembershipIsScopedToItsFamilyAndUser()
    {
        var owner = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var space = new FamilySpace(owner, " Home ");
        var otherSpace = new FamilySpace(Guid.NewGuid(), "Other");
        var membership = space.AddMember(owner, memberId, FamilyPermissions.ViewExpenses);

        Assert.Equal("Home", space.Name);
        Assert.True(space.IsParticipant(owner, None));
        Assert.True(space.IsParticipant(memberId, membership));
        Assert.False(space.IsParticipant(Guid.NewGuid(), membership));
        Assert.False(otherSpace.IsParticipant(memberId, membership));
        Assert.False(space.IsParticipant(memberId, None));
        Assert.False(space.IsParticipant(Guid.Empty, membership));
        Assert.True(space.HasPermission(memberId, FamilyPermissions.ViewExpenses, membership));
        Assert.False(space.HasPermission(memberId, FamilyPermissions.CreateExpenses, membership));
        Assert.False(space.HasPermission(memberId, FamilyPermissions.None, membership));
        Assert.False(space.HasPermission(memberId, (FamilyPermissions)128, membership));
    }

    [Fact]
    public void OnlyTheOwnerCanAddDistinctMembers()
    {
        var owner = Guid.NewGuid();
        var space = new FamilySpace(owner, "Home");

        Assert.Throws<UnauthorizedAccessException>(() => space.AddMember(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => space.AddMember(owner, Guid.Empty));
        Assert.Throws<ArgumentException>(() => space.AddMember(owner, owner));
        Assert.Throws<ArgumentOutOfRangeException>(() => space.AddMember(owner, Guid.NewGuid(), (FamilyPermissions)128));
        Assert.Throws<ArgumentException>(() => new FamilySpace(Guid.Empty, "Home"));
        Assert.Throws<ArgumentException>(() => new FamilySpace(owner, " "));
    }

    [Fact]
    public void ParticipantsCanCreateAndUpdateExpensesWithinTheirSpace()
    {
        var owner = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var space = new FamilySpace(owner, "Home");
        var membership = space.AddMember(owner, memberId,
            FamilyPermissions.ManageCategories | FamilyPermissions.CreateExpenses | FamilyPermissions.EditOwnExpenses);
        var category = space.AddCategory(memberId, membership, " Groceries ");
        var expense = space.AddExpense(memberId, membership, category, 1250,
            new CurrencyCode("usd"), new DateOnly(2026, 12, 11), " Weekly groceries ");
        var updated = space.ChangeExpense(memberId, membership, expense, category, 1500,
            new CurrencyCode("USD"), new DateOnly(2026, 12, 12), "Dinner");

        Assert.Equal("Groceries", category.Name);
        Assert.Equal(space.Id.Key, expense.FamilySpaceId);
        Assert.Equal(category.Id.Key, expense.CategoryId);
        Assert.Equal(memberId, expense.CreatedById);
        Assert.Equal("USD", expense.Currency.Value);
        Assert.Equal("Weekly groceries", expense.Description);
        Assert.Equal(expense.Id.Key, updated.Id.Key);
        Assert.Equal(2, updated.Id.Version);
        Assert.Equal(1500, updated.AmountMinorUnits);
    }

    [Fact]
    public void FamilyPermissionChangesAreOwnerControlledAndSpaceScoped()
    {
        var owner = Guid.NewGuid();
        var member = Guid.NewGuid();
        var space = new FamilySpace(owner, "Home");
        var otherSpace = new FamilySpace(Guid.NewGuid(), "Other");
        var assignment = space.AddMember(owner, member);
        var updated = space.ChangeMemberPermissions(owner, assignment, FamilyPermissions.ViewExpenses);

        Assert.False(space.HasPermission(member, FamilyPermissions.ViewExpenses, assignment));
        Assert.True(space.HasPermission(member, FamilyPermissions.ViewExpenses, updated));
        Assert.Equal(assignment.Id, updated.Id);
        Assert.Throws<UnauthorizedAccessException>(() =>
            space.ChangeMemberPermissions(member, updated, FamilyPermissions.None));
        Assert.Throws<ArgumentException>(() =>
            otherSpace.ChangeMemberPermissions(otherSpace.OwnerId, updated, FamilyPermissions.None));
    }

    [Fact]
    public void NonparticipantsAndCrossSpaceCategoriesAreRejected()
    {
        var owner = Guid.NewGuid();
        var space = new FamilySpace(owner, "Home");
        var otherSpace = new FamilySpace(Guid.NewGuid(), "Other");
        var category = space.AddCategory(owner, None, "Food");
        var otherCategory = otherSpace.AddCategory(otherSpace.OwnerId, None, "Travel");
        var expense = space.AddExpense(owner, None, category, 100,
            new CurrencyCode("USD"), new DateOnly(2026, 12, 11), "Lunch");

        Assert.Throws<UnauthorizedAccessException>(() => space.AddCategory(Guid.NewGuid(), None, "Travel"));
        Assert.Throws<UnauthorizedAccessException>(() =>
            space.ChangeExpense(Guid.NewGuid(), None, expense, category, 100, new CurrencyCode("USD"),
                new DateOnly(2026, 12, 11), "Lunch"));
        Assert.Throws<ArgumentException>(() =>
            space.AddExpense(owner, None, otherCategory, 100, new CurrencyCode("USD"),
                new DateOnly(2026, 12, 11), "Cross-space"));
        Assert.Throws<ArgumentException>(() =>
            space.ChangeExpense(owner, None, expense, otherCategory, 100, new CurrencyCode("USD"),
                new DateOnly(2026, 12, 11), "Cross-space"));
    }

    [Fact]
    public void InvalidExpenseValuesAreRejected()
    {
        var owner = Guid.NewGuid();
        var space = new FamilySpace(owner, "Home");
        var category = space.AddCategory(owner, None, "Food");

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            space.AddExpense(owner, None, category, 0, new CurrencyCode("USD"),
                new DateOnly(2026, 12, 11), "Lunch"));
        Assert.Throws<ArgumentException>(() =>
            space.AddExpense(owner, None, category, 100, new CurrencyCode("USD"),
                new DateOnly(2026, 12, 11), " "));
    }
}
