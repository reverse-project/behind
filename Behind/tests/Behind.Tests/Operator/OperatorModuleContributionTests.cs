using System.Collections.Immutable;
using System.Security.Claims;
using Behind.Common;
using Behind.Common.Modules;
using Behind.Operator.Common;
using Behind.Operator.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorModuleContributionTests
{
    [Fact]
    public async Task CatalogContributionsRespectFiltersAndScopedLifetime()
    {
        var configuration = new ConfigurationManager();
        var state = new State();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton(state)
            .AddModule(new ModuleDescriptor("sample", "Sample")
            {
                ServiceContributions =
                [
                    OperatorExecutorContribution.For<SampleExecutor>(),
                    OperatorExecutorContribution.For<ConsoleExecutor>()
                ]
            });
        using var provider = services.BuildServiceProvider();
        var modules = provider.GetRequiredService<ModuleCatalog>();
        var availability = provider.GetRequiredService<ModuleAvailability>();
        var authorization = Substitute.For<IAuthorizationService>();
        await using (var scope = provider.CreateAsyncScope())
        {
            var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            configuration["Backend:Modules:sample"] = "false";
            Assert.Empty(await Capabilities(http, modules, availability, authorization));
            Assert.Equal(0, state.Created);
            configuration["Backend:Modules:sample"] = "true";
            authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
                .Returns(AuthorizationResult.Failed());
            Assert.Empty(await Capabilities(http, modules, availability, authorization));
            authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
                .Returns(AuthorizationResult.Success());
            Assert.Equal("sample.node", Assert.Single(await Capabilities(http, modules, availability, authorization)).Key);
            state.Available = false;
            Assert.Empty(await Capabilities(http, modules, availability, authorization));
            state.Available = true;
            configuration["Backend:Modules:sample"] = "false";
            Assert.Empty(await Capabilities(http, modules, availability, authorization));
            configuration["Backend:Modules:sample"] = "true";
            Assert.Empty(await Capabilities(http, ModuleCatalog.Empty, availability, authorization));
            Assert.Equal(1, state.Created);
        }
        Assert.Equal(1, state.Disposed);
    }

    [Fact]
    public async Task CatalogContributionCannotClaimAnotherModule()
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationManager())
            .AddModule(new ModuleDescriptor("sample", "Sample")
            {
                ServiceContributions = [OperatorExecutorContribution.For<WrongOwnerExecutor>()]
            });
        using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Capabilities(http, provider.GetRequiredService<ModuleCatalog>(),
                provider.GetRequiredService<ModuleAvailability>(), Substitute.For<IAuthorizationService>()));
        Assert.Contains("does not belong", failure.Message);
    }

    [Fact]
    public async Task CatalogAndExplicitHostExecutorsAreBothDiscoverable()
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationManager())
            .AddSingleton(new State())
            .AddModule(new ModuleDescriptor("sample", "Sample")
            {
                ServiceContributions = [OperatorExecutorContribution.For<SampleExecutor>()]
            });
        using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());
        var host = Substitute.For<IOperatorNodeExecutor>();
        host.Capability.Returns(CreateCapability("sample.host", OperatorHost.Web, []));
        var result = await OperatorEndpoints.Capabilities([host], provider.GetRequiredService<ModuleCatalog>(),
            provider.GetRequiredService<ModuleAvailability>(), authorization,
            new DefaultHttpContext { RequestServices = scope.ServiceProvider });
        var capabilities = Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)result).Value);
        Assert.Equal(["sample.host", "sample.node"], capabilities.Select(item => item.Key));
    }

    private static async Task<IReadOnlyList<OperatorCapabilityResponse>> Capabilities(
        HttpContext http, ModuleCatalog modules, ModuleAvailability availability, IAuthorizationService authorization)
    {
        var result = await OperatorEndpoints.Capabilities([], modules, availability, authorization, http);
        return Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)result).Value);
    }

    public sealed class State
    {
        public int Created { get; set; }
        public int Disposed { get; set; }
        public bool Available { get; set; } = true;
    }

    public sealed class SampleExecutor(State state) : IOperatorNodeExecutor, IOperatorNodeExecutorAvailability, IDisposable
    {
        private readonly State _state = Created(state);

        private static State Created(State state)
        {
            state.Created++;
            return state;
        }

        public OperatorCapability Capability => CreateCapability("sample.node", OperatorHost.Web, ["Sample.Read"]);
        public bool IsAvailable => _state.Available;
        public ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
            OperatorNodeExecution execution, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Valid(ImmutableDictionary<string, OperatorValue>.Empty));
        public void Dispose() => _state.Disposed++;
    }

    public sealed class ConsoleExecutor : IOperatorNodeExecutor
    {
        public OperatorCapability Capability => CreateCapability("sample.console", OperatorHost.Console, []);
        public ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
            OperatorNodeExecution execution, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Valid(ImmutableDictionary<string, OperatorValue>.Empty));
    }

    public sealed class WrongOwnerExecutor : IOperatorNodeExecutor
    {
        public OperatorCapability Capability => CreateCapability("other.node", OperatorHost.Web, []);
        public ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
            OperatorNodeExecution execution, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Valid(ImmutableDictionary<string, OperatorValue>.Empty));
    }

    private static OperatorCapability CreateCapability(string key, OperatorHost host, ImmutableArray<string> permissions) =>
        new(new OperatorCapabilityReference(key, new Version(1, 0)), key, OperatorNodeKind.Query,
            OperatorStage.DataCollection, [], [], [host], permissions, false, OperatorRetrySafety.Never);
}
