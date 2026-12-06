using Behind.Common;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorServiceExecutionAuthorization(
    Guid serviceUser,
    OperatorTriggerKind trigger,
    IModuleServiceUserAuthorization serviceUsers,
    ModuleCatalog modules,
    ModuleAvailability availability) : IOperatorExecutionAuthorization
{
    public async ValueTask<Validation<ValueTuple>> ValidateAsync(
        OperatorCapability capability, OperatorRunContext context, CancellationToken cancellationToken)
    {
        var separator = capability.Reference.Key.IndexOf('.');
        if (serviceUser == Guid.Empty || !Enum.IsDefined(trigger)
            || context.IdentityId != serviceUser || context.Trigger != trigger
            || separator <= 0 || !capability.Hosts.Contains(OperatorHost.Web)
            || !modules.Modules.Any(module => module.Key == OperatorModule.Descriptor.Key)
            || !availability.IsEnabled(OperatorModule.Descriptor.Key)
            || !modules.Modules.Any(module => module.Key == capability.Reference.Key[..separator])
            || !availability.IsEnabled(capability.Reference.Key[..separator])
            || !await serviceUsers.HoldsGrants(serviceUser,
                capability.RequiredPermissions.Add(OperatorModule.WriteGrant), cancellationToken))
        {
            return Invalid<ValueTuple>(Error("operator.execution.authorization.denied"));
        }
        return Valid(default(ValueTuple));
    }
}
