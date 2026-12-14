using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Tests.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CoreDatabase.Commands;

public sealed class EmailAddressCommandsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);
    private readonly TestDbContextFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private static IEmailQueries.Address AddressOf(IEmailCommands.AddressResult result) =>
        result.Address.Match(
            () => throw new InvalidOperationException("Expected a saved email address."),
            address => address);

    private async Task<Guid> User(string email = "owner@test.com")
    {
        await using var context = _factory.CreateContext();
        return await DatabaseSeedHelper.SeedHumanUserAsync(context, email);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Add_PersistsNormalizedAddressAndConfiguredConfirmation(bool required)
    {
        var userId = await User();
        await using (var context = _factory.CreateContext())
        {
            var result = await new EmailCommands(context, new FixedTimeProvider(Now))
                .SaveAddress(userId, None, " Second@Test.com ", required);
            Assert.Equal(IEmailCommands.AddressStatus.Saved, result.Status);
            Assert.Equal("second@test.com", AddressOf(result).Value);
            Assert.Equal(required ? null : (DateTimeOffset?)Now, AddressOf(result).ConfirmedAt.ToNullable());
        }

        await using var read = _factory.CreateContext();
        var addresses = await new EmailQueries(read).Addresses(userId);
        Assert.Equal(2, addresses.Count);
        Assert.Contains(addresses, address => address.Value == "owner@test.com");
        Assert.Contains(addresses, address => address.Value == "second@test.com");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Edit_ResetsOnlyTheEditedAddressAndPreservesItsIdentity(bool required)
    {
        var userId = await User();
        Guid id;
        await using (var context = _factory.CreateContext())
        {
            var commands = new EmailCommands(context, new FixedTimeProvider(Now));
            var first = Assert.Single(await new EmailQueries(context).Addresses(userId));
            id = first.Id;
            await commands.ConfirmAddress(userId, id, first.Value);
            await commands.SaveAddress(userId, None, "second@test.com", false);
        }

        await using (var context = _factory.CreateAuditedContext(AuditActor.ForUser(userId)))
        {
            var result = await new EmailCommands(context, new FixedTimeProvider(Now.AddDays(1)))
                .SaveAddress(userId, Some(id), "Replacement@test.com", required);
            Assert.Equal(id, AddressOf(result).Id);
            Assert.Equal(required ? null : (DateTimeOffset?)Now.AddDays(1), AddressOf(result).ConfirmedAt.ToNullable());
        }

        await using var read = _factory.CreateContext();
        var addresses = await new EmailQueries(read).Addresses(userId);
        Assert.Equal("replacement@test.com", Assert.Single(addresses, address => address.Id == id).Value);
        Assert.Equal(Now, Assert.Single(addresses, address => address.Value == "second@test.com").ConfirmedAt);
        Assert.Equal(userId, await read.Emails.Where(email => EF.Property<Guid>(email, "Id") == id)
            .Select(email => EF.Property<Guid>(email, "UserId")).SingleAsync());
        var updated = Assert.IsType<AuditLogEntry.Updated>(Assert.Single(await read.AuditLogEntries.ToListAsync()).Action);
        Assert.Contains(updated.Differences, difference => difference.PropertyName == nameof(Email.Value));
        var labels = await read.ResolveAuditLabelsAsync([id], []);
        Assert.Equal("replacement@test.com", labels.Values[id]);
    }

    [Fact]
    public async Task UnchangedAddress_KeepsExistingConfirmation()
    {
        var userId = await User();
        await using var context = _factory.CreateContext();
        var commands = new EmailCommands(context, new FixedTimeProvider(Now));
        var address = Assert.Single(await new EmailQueries(context).Addresses(userId));
        await commands.ConfirmAddress(userId, address.Id, address.Value);
        context.ChangeTracker.Clear();
        var result = await commands.SaveAddress(userId, Some(address.Id), "OWNER@Test.com", true);
        Assert.Equal(Now, AddressOf(result).ConfirmedAt.ToNullable());
    }

    [Fact]
    public async Task DuplicateAddresses_AreRejectedWithinAndAcrossAccounts()
    {
        var userId = await User();
        await User("other@test.com");
        await User("Legacy@TEST.com");
        await using var context = _factory.CreateContext();
        var commands = new EmailCommands(context, TimeProvider.System);
        foreach (var value in new[] { "OWNER@test.com", "OTHER@test.com", "legacy@test.com" })
        {
            Assert.Equal(IEmailCommands.AddressStatus.InUse,
                (await commands.SaveAddress(userId, None, value, true)).Status);
        }

        Assert.Single(await new EmailQueries(context).Addresses(userId));
    }

    [Fact]
    public async Task EditRemoveAndConfirm_CannotTouchAnotherUsersAddress()
    {
        var userId = await User();
        var otherId = await User("other@test.com");
        await using var context = _factory.CreateContext();
        var address = Assert.Single(await new EmailQueries(context).Addresses(otherId));
        var commands = new EmailCommands(context, TimeProvider.System);
        Assert.Equal(IEmailCommands.AddressStatus.NotFound,
            (await commands.SaveAddress(userId, Some(address.Id), "changed@test.com", true)).Status);
        Assert.Equal(IEmailCommands.AddressStatus.NotFound, await commands.RemoveAddress(userId, address.Id));
        Assert.False(await commands.ConfirmAddress(userId, address.Id, address.Value));
        Assert.True(Assert.Single(await new EmailQueries(context).Addresses(otherId)).ConfirmedAt.IsNone());
    }

    [Fact]
    public async Task Remove_RetainsAtLeastOneAddress()
    {
        var userId = await User();
        await using var context = _factory.CreateContext();
        var commands = new EmailCommands(context, TimeProvider.System);
        var first = Assert.Single(await new EmailQueries(context).Addresses(userId));
        Assert.Equal(IEmailCommands.AddressStatus.LastAddress, await commands.RemoveAddress(userId, first.Id));
        var second = await commands.SaveAddress(userId, None, "second@test.com", true);
        Assert.Equal(IEmailCommands.AddressStatus.Saved,
            await commands.RemoveAddress(userId, AddressOf(second).Id));
        Assert.Equal(IEmailCommands.AddressStatus.LastAddress, await commands.RemoveAddress(userId, first.Id));
    }

    [Fact]
    public async Task Confirmation_RejectsReplacedOrRemovedAddressAndKeepsFirstTimestamp()
    {
        var userId = await User();
        await using var context = _factory.CreateContext();
        var commands = new EmailCommands(context, new FixedTimeProvider(Now));
        var added = AddressOf(await commands.SaveAddress(userId, None, "second@test.com", true));
        await commands.SaveAddress(userId, Some(added.Id), "changed@test.com", true);
        Assert.False(await commands.ConfirmAddress(userId, added.Id, added.Value));
        Assert.True(await commands.ConfirmAddress(userId, added.Id, "changed@test.com"));
        context.ChangeTracker.Clear();
        Assert.True(await new EmailCommands(context, new FixedTimeProvider(Now.AddDays(1)))
            .ConfirmAddress(userId, added.Id, "changed@test.com"));
        Assert.Equal(Now, Assert.Single(await new EmailQueries(context).Addresses(userId), address => address.Id == added.Id)
            .ConfirmedAt.ToNullable());
        await commands.RemoveAddress(userId, added.Id);
        Assert.False(await commands.ConfirmAddress(userId, added.Id, "changed@test.com"));
    }
}
