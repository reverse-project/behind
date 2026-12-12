using Behind.Accounting.Common;
using Behind.Accounting.Database;
using Behind.Accounting.Domain;
using Behind.Accounting.WebApi;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Authorization;
using Behind.Core.WebApi;
using Behind.Core.WebApi.Identity;
using Behind.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using System.Security.Claims;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Accounting;

public class AccountingAuthorizationTests
{
    [Fact]
    public void AccountingGrantsAreProvidedByTheSystemCatalog()
    {
        var modules = ModuleCatalog.Create([AccountingWebModule.Descriptor]);
        Assert.True(modules.IsValid);
        var catalog = AccessCatalog.From(modules.GetOrElse(ModuleCatalog.Empty));
        Assert.True(catalog.IsValid);
        var access = catalog.GetOrElse(AccessCatalog.Core);

        Assert.True(access.IsKnownGrant(AccountingModule.Read));
        Assert.True(access.IsKnownGrant(AccountingModule.Write));
        Assert.True(access.IsKnownGrant(AccountingModule.Manage));
        Assert.DoesNotContain(AccountingModule.Read,
            access.FindRole(BuiltInAccess.Users.Id).Match(
                () => throw new InvalidOperationException(),
                role => role.Role.GrantNames));

        using var services = new ServiceCollection()
            .AddSingleton(Substitute.For<IModuleIdentity>())
            .AddSingleton(Substitute.For<IAuthorizationService>())
            .AddSingleton(Substitute.For<IModuleFamilyRelationships>())
            .AddSingleton<IConfiguration>(new ConfigurationManager())
            .AddModule(AccountingWebModule.Descriptor)
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AccountingAuthorization>());
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("hu-HU")]
    public void RegisteredModuleServesItsLocaleBundle(string locale)
    {
        var catalog = ModuleCatalog.Create([AccountingWebModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
        var provider = EmbeddedFrontend.CreateFileProvider(null, catalog);

        Assert.True(provider.GetFileInfo($"modules/accounting/locales/{locale}.json").Exists);
    }

    [Fact]
    public async Task WebHostRegistersAccountingGrants()
    {
        using var configuration = new TemporarySiteConfiguration("accounting");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = configuration.ConfigDirectory
        });
        await using var application = builder.AddWeb().Build();

        Assert.Contains(application.Services.GetRequiredService<ModuleCatalog>().Modules,
            module => module.Key == AccountingWebModule.Descriptor.Key);
        Assert.True(application.Services.GetRequiredService<AccessCatalog>().IsKnownGrant(AccountingModule.Read));
        using var scope = application.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AccountingAuthorization>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<FamilySpaceStore>());
    }

    [Fact]
    public async Task GrantsAndCurrentFamilyMembershipAreBothRequired()
    {
        var owner = Guid.NewGuid();
        var member = Guid.NewGuid();
        var space = new FamilySpace(owner, "Home");
        var otherSpace = new FamilySpace(Guid.NewGuid(), "Other");
        var membership = space.AddMember(owner, member, FamilyPermissions.ViewExpenses | FamilyPermissions.CreateExpenses);
        var context = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(context).Returns(Task.FromResult<Guid?>(member));
        var grants = new HashSet<string> { AccountingModule.Read, AccountingModule.Write };
        var authorization = Authorization(grants);
        var relationships = Substitute.For<IModuleFamilyRelationships>();
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>()).Returns(true);
        relationships.IsActiveMember(owner, owner, Arg.Any<CancellationToken>()).Returns(true);
        var access = new AccountingAuthorization(
            identity, authorization, new ModuleAvailability(new ConfigurationManager()), relationships);

        Assert.True(await access.CanRead(context, space, membership));
        Assert.True(await access.CanCreateExpense(context, space, membership));
        Assert.False(await access.CanManageCategories(context, space, membership));
        Assert.False(await access.CanRead(context, space, None));
        Assert.False(await access.CanRead(context, otherSpace, membership));
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>()).Returns(false);
        Assert.False(await access.CanRead(context, space, membership));
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>()).Returns(true);
        grants.Remove(AccountingModule.Read);
        Assert.False(await access.CanRead(context, space, membership));

        identity.UserId(context).Returns(Task.FromResult<Guid?>(owner));
        Assert.False(await access.CanRead(context, space, None));
        Assert.False(await access.CanManageMembers(context, space));
        grants.Add(AccountingModule.Manage);
        Assert.True(await access.CanManageMembers(context, space));
        Assert.True(await access.CanGrantMemberPermissions(context, space, member));
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>()).Returns(false);
        Assert.False(await access.CanGrantMemberPermissions(context, space, member));
        identity.UserId(context).Returns(Task.FromResult<Guid?>(member));
        Assert.False(await access.CanManageMembers(context, space));
        identity.UserId(context).Returns(Task.FromResult<Guid?>(null));
        Assert.False(await access.CanCreateExpense(context, space, membership));
    }

    [Fact]
    public async Task EditingOthersExpensesRequiresManageGrantAndMembership()
    {
        var owner = Guid.NewGuid();
        var member = Guid.NewGuid();
        var space = new FamilySpace(owner, "Home");
        var membership = space.AddMember(owner, member, FamilyPermissions.CreateExpenses | FamilyPermissions.EditOwnExpenses);
        var category = space.AddCategory(owner, None, "Food");
        var ownExpense = space.AddExpense(member, membership, category, 100,
            new CurrencyCode("USD"), new DateOnly(2026, 12, 11), "Lunch");
        var otherExpense = space.AddExpense(owner, None, category, 100,
            new CurrencyCode("USD"), new DateOnly(2026, 12, 11), "Dinner");
        var context = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(context).Returns(Task.FromResult<Guid?>(member));
        var grants = new HashSet<string> { AccountingModule.Write };
        var relationships = Substitute.For<IModuleFamilyRelationships>();
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>()).Returns(true);
        var access = new AccountingAuthorization(
            identity, Authorization(grants), new ModuleAvailability(new ConfigurationManager()), relationships);

        Assert.True(await access.CanEditExpense(context, space, membership, ownExpense));
        Assert.False(await access.CanEditExpense(context, space, membership, otherExpense));
        grants.Add(AccountingModule.Manage);
        Assert.False(await access.CanEditExpense(context, space, membership, otherExpense));
        var elevated = space.ChangeMemberPermissions(owner, membership,
            FamilyPermissions.CreateExpenses | FamilyPermissions.EditOwnExpenses | FamilyPermissions.EditAnyExpenses);
        Assert.True(await access.CanEditExpense(context, space, elevated, otherExpense));
        Assert.False(await access.CanEditExpense(context, space, None, otherExpense));
        Assert.False(await access.CanEditExpense(context, new FamilySpace(Guid.NewGuid(), "Other"),
            elevated, otherExpense));
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>()).Returns(false);
        Assert.False(await access.CanEditExpense(context, space, elevated, otherExpense));
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>()).Returns(true);
        grants.Clear();
        Assert.False(await access.CanEditExpense(context, space, membership, ownExpense));
    }

    [Fact]
    public async Task RealGrantHandlerChecksLiveAccessAndModuleAvailability()
    {
        var sessionId = Guid.NewGuid();
        var member = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var space = new FamilySpace(owner, "Home");
        var membership = space.AddMember(owner, member, FamilyPermissions.ViewExpenses);
        var sessions = Substitute.For<ISessionQueries>();
        var access = Substitute.For<IAccessQueries>();
        sessions.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>()).Returns(
            Some<(Session, Guid)>((new ValidSession(AccessToken.Create(new GuestUser(None)),
                RefreshToken.Create(new GuestUser(None)), "ip", "agent"), member)));
        var granted = true;
        access.GetUserAccess(member, Arg.Any<CancellationToken>()).Returns(_ =>
            new UserAccess([], granted ? [(Grant)AccountingModule.Read] : [], []));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("session_id", sessionId.ToString())], "test"));
        var context = new DefaultHttpContext { User = principal };
        var accessor = new HttpContextAccessor { HttpContext = context };
        var configuration = new ConfigurationManager();
        var relationships = Substitute.For<IModuleFamilyRelationships>();
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>()).Returns(true);
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton(sessions)
            .AddSingleton(access)
            .AddSingleton(relationships)
            .AddSingleton<IHttpContextAccessor>(accessor)
            .AddScoped<IModuleIdentity, ModuleIdentity>()
            .AddModule(AccountingWebModule.Descriptor)
            .AddGrantAuthorization()
            .BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<AccountingAuthorization>();

        Assert.True(await authorization.CanRead(context, space, membership));
        granted = false;
        Assert.False(await authorization.CanRead(context, space, membership));
        granted = true;
        configuration["Backend:Modules:accounting"] = "false";
        Assert.False(await authorization.CanRead(context, space, membership));
    }

    private static IAuthorizationService Authorization(HashSet<string> grants)
    {
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(
                Arg.Any<System.Security.Claims.ClaimsPrincipal>(),
                Arg.Any<object?>(),
                Arg.Any<string>())
            .Returns(call => Task.FromResult(
                grants.Contains(call.ArgAt<string>(2)) ? AuthorizationResult.Success() : AuthorizationResult.Failed()));
        return authorization;
    }
}
