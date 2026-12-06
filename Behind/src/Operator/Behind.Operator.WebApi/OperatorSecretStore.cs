using Behind.Common;
using Behind.Operator.Common;
using Microsoft.Extensions.DependencyInjection;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorSecretStore(IServiceProvider services) : IOperatorSecretStore
{
    public async ValueTask<Option<ReadOnlyMemory<byte>>> ReadAsync(
        OperatorSecretReference reference, OperatorRunContext context, CancellationToken cancellationToken)
    {
        if (context.IdentityId == Guid.Empty || reference.Provider != "operator"
            || !Guid.TryParse(reference.Key, out var id) || id == Guid.Empty)
        {
            return None;
        }
        var value = await services.GetRequiredService<OperatorConnectionManagement>()
            .ReadSecret(id, context.IdentityId, cancellationToken);
        return value is null ? None : Some<ReadOnlyMemory<byte>>(value);
    }
}
