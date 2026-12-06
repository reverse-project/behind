using System.Collections.Immutable;
using System.Security.Claims;
using Behind.Common;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Operator.Common;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Behind.Operator.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorSiteVersionExecutorTests
{
    [Fact]
    public async Task ReadsExactRevisionForRunIdentityAndRejectsInvalidInputs()
    {
        var sites = Substitute.For<IModuleSiteVersions>();
        var user = Guid.NewGuid();
        var id = new VersionedKey<Guid>(Guid.NewGuid(), 3);
        sites.FindUnlocalized(user, id, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleSiteVersions.SiteVersion(id, "Title", "slug", "Content")));
        using var services = Services(sites);
        var executor = new OperatorSiteVersionExecutor(services);
        var execution = Execution(user, id.Key.ToString(), 3);

        var result = await executor.ExecuteAsync(execution, default);

        Assert.True(result.IsValid);
        var values = result.Match(_ => throw new InvalidOperationException(), value => value);
        var site = Assert.IsType<OperatorObject>(values["result"]);
        Assert.Equal("Content", Assert.IsType<OperatorText>(site.Values["content"]).Value);
        Assert.Equal(3, Assert.IsType<OperatorNumber>(site.Values["version"]).Value);
        await sites.Received(1).FindUnlocalized(user, id, Arg.Any<CancellationToken>());
        Assert.False((await executor.ExecuteAsync(Execution(user, id.Key.ToString(), 1.5m), default)).IsValid);
        Assert.False((await executor.ExecuteAsync(Execution(user, "invalid", 1), default)).IsValid);
        await sites.Received(1).FindUnlocalized(Arg.Any<Guid>(), Arg.Any<VersionedKey<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DiscoveryRequiresTheSiteReadGrant()
    {
        var sites = Substitute.For<IModuleSiteVersions>();
        var limits = Substitute.For<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>();
        limits.Value.Returns(new OperatorBuiltInNodeConfiguration());
        var configuration = new ConfigurationManager();
        using var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton(sites)
            .AddSingleton(limits)
            .AddModule(OperatorModule.Descriptor)
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(call => call.ArgAt<string>(2) == "Site.Read"
                ? AuthorizationResult.Failed() : AuthorizationResult.Success());
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var result = await OperatorEndpoints.Capabilities([], services.GetRequiredService<ModuleCatalog>(),
            services.GetRequiredService<ModuleAvailability>(), authorization, http);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)result).Value));
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());
        result = await OperatorEndpoints.Capabilities([], services.GetRequiredService<ModuleCatalog>(),
            services.GetRequiredService<ModuleAvailability>(), authorization, http);
        Assert.Equal("operator.entity.site-version",
            Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)result).Value)).Key);
    }

    [Fact]
    public async Task GraphExecutesSiteReadWithAuthorization()
    {
        var sites = Substitute.For<IModuleSiteVersions>();
        var user = Guid.NewGuid();
        var id = new VersionedKey<Guid>(Guid.NewGuid(), 2);
        sites.FindUnlocalized(user, id, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleSiteVersions.SiteVersion(id, "Title", "slug", "Content")));
        using var services = Services(sites);
        var executor = new OperatorSiteVersionExecutor(services);
        var authorization = Substitute.For<IOperatorExecutionAuthorization>();
        authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
            .Returns(new ValueTask<Validation<ValueTuple>>(Valid(new ValueTuple())));
        var node = new OperatorNode(Guid.NewGuid(), "Site", executor.Capability.Reference,
            ImmutableDictionary<string, OperatorInput>.Empty
                .Add("id", new OperatorLiteralInput(new OperatorText(id.Key.ToString())))
                .Add("version", new OperatorLiteralInput(new OperatorNumber(id.Version))), None);
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Read site", [node],
            [], [], [], OperatorErrorPolicy.Stop, None)
        {
            Outputs = [new OperatorGraphOutput("site", OperatorDataType.Object, new OperatorOutputInput(node.Id, "result"))]
        };
        var result = await new OperatorExecutionEngine([executor], authorization, NullLogger<OperatorExecutionEngine>.Instance)
            .ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, [],
                new OperatorRunContext(user, OperatorTriggerKind.Manual, "site", DateTimeOffset.UtcNow),
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web);

        var run = result.Match(_ => throw new InvalidOperationException(), value => value);
        Assert.Equal(OperatorRunStatus.Succeeded, run.Run.Status);
        Assert.IsType<OperatorObject>(run.Root.Outputs["site"]);
        await authorization.Received().ValidateAsync(executor.Capability, Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>());
        sites.ClearReceivedCalls();
        var checks = 0;
        authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
            .Returns(_ => new ValueTask<Validation<ValueTuple>>(
                ++checks == 1 ? Valid(new ValueTuple()) : Invalid<ValueTuple>(Error("denied"))));
        result = await new OperatorExecutionEngine([executor], authorization, NullLogger<OperatorExecutionEngine>.Instance)
            .ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, [],
                new OperatorRunContext(user, OperatorTriggerKind.Schedule, "site", DateTimeOffset.UtcNow),
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web);
        run = result.Match(_ => throw new InvalidOperationException(), value => value);
        Assert.Equal(OperatorRunStatus.Failed, run.Run.Status);
        await sites.DidNotReceive().FindUnlocalized(Arg.Any<Guid>(), Arg.Any<VersionedKey<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MissingSiteLimitsAndCancellationFailClosed()
    {
        var sites = Substitute.For<IModuleSiteVersions>();
        var user = Guid.NewGuid();
        var id = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        using var services = Services(sites, 3);
        var executor = new OperatorSiteVersionExecutor(services);
        var execution = Execution(user, id.Key.ToString(), 1);
        sites.FindUnlocalized(user, id, Arg.Any<CancellationToken>())
            .Returns(None);
        Assert.False((await executor.ExecuteAsync(execution, default)).IsValid);
        sites.FindUnlocalized(user, id, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleSiteVersions.SiteVersion(id, "Title", "slug", "Content")));
        Assert.False((await executor.ExecuteAsync(execution, default)).IsValid);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await executor.ExecuteAsync(execution, cancellation.Token));
    }

    private static ServiceProvider Services(IModuleSiteVersions sites, int maximumText = 100)
    {
        var limits = Substitute.For<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>();
        limits.Value.Returns(new OperatorBuiltInNodeConfiguration { MaximumTextCharacters = maximumText });
        return new ServiceCollection()
            .AddSingleton(sites)
            .AddSingleton(limits)
            .BuildServiceProvider();
    }

    private static OperatorNodeExecution Execution(Guid user, string id, decimal version) =>
        new(new OperatorNodeAddress([], Guid.NewGuid()),
            new OperatorExecutionNode(Guid.NewGuid(), "Site", new("operator.entity.site-version", new Version(1, 0, 0))),
            new OperatorRunContext(user, OperatorTriggerKind.Manual, "site", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty
                .Add("id", new OperatorText(id)).Add("version", new OperatorNumber(version)), "key");
}
