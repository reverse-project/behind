using System.Collections.Immutable;
using Behind.Common;
using Behind.Common.WebApi;
using Behind.Operator.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

public sealed class OperatorSiteVersionExecutor(IServiceProvider services) : IOperatorNodeExecutor, IOperatorNodeExecutorAvailability
{
    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference("operator.entity.site-version", new Version(1, 0, 0)),
        "operator.entity.site-version", OperatorNodeKind.EntityOperation, OperatorStage.DataCollection,
        [new("id", OperatorDataType.Text, true), new("version", OperatorDataType.Number, true)],
        [new("result", OperatorDataType.Object, true)],
        ImmutableHashSet.Create(OperatorHost.Web), [OperatorModule.ReadGrant, "Site.Read"],
        false, OperatorRetrySafety.Idempotent);

    public bool IsAvailable => services.GetService<IModuleSiteVersions>() is not null
        && services.GetService<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>() is not null;

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (execution.Context.IdentityId == Guid.Empty
            || execution.Inputs.Count != 2
            || !execution.Inputs.TryGetValue("id", out var idInput)
            || idInput is not OperatorText idText || !Guid.TryParse(idText.Value, out var id) || id == Guid.Empty
            || !execution.Inputs.TryGetValue("version", out var versionInput)
            || versionInput is not OperatorNumber version || version.Value < 1
            || version.Value > long.MaxValue || decimal.Truncate(version.Value) != version.Value)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.entity.site.invalid"));
        }
        var sites = services.GetService<IModuleSiteVersions>();
        var limits = services.GetService<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>();
        if (sites is null || limits is null)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.entity.site.unavailable"));
        }
        var result = await sites.FindUnlocalized(
            execution.Context.IdentityId, new VersionedKey<Guid>(id, (long)version.Value), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Match(
            () => Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.entity.site.unavailable")),
            site => (long)site.Title.Length + site.Slug.Length + site.Content.Length
                    > limits.Value.MaximumTextCharacters
                ? Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.resource.limit"))
                : Valid(ImmutableDictionary<string, OperatorValue>.Empty.Add("result",
                    new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                    .Add("id", new OperatorText(site.Id.Key.ToString("D")))
                    .Add("version", new OperatorNumber(site.Id.Version))
                    .Add("title", new OperatorText(site.Title))
                    .Add("slug", new OperatorText(site.Slug))
                    .Add("content", new OperatorText(site.Content))))));
    }
}
