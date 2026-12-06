using System.Collections.Immutable;
using System.Globalization;
using Behind.Operator.Common;

namespace Behind.Operator.Domain;

public static class OperatorDatasetCapabilities
{
    public static OperatorCapability Create(OperatorDataModel model, OperatorDatasetOperation operation)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!model.Validate().IsValid || !Enum.IsDefined(operation))
        {
            throw new ArgumentException("A valid dataset model and operation are required.");
        }
        var read = operation == OperatorDatasetOperation.Read;
        var fields = model.Fields.Select(field => new OperatorPort(field.Name, field.Type, field.Required)).ToImmutableArray();
        return new OperatorCapability(
            new OperatorCapabilityReference($"operator.dataset.{model.Id.Key:D}.{model.Id.Version.ToString(CultureInfo.InvariantCulture)}.{(read ? "read" : "write")}",
                new Version(1, 0, 0)),
            read ? "operator.dataset.read" : "operator.dataset.write",
            OperatorNodeKind.EntityOperation, OperatorStage.Execution,
            read ? model.Fields.Where(field => field.Identifier)
                .Select(field => new OperatorPort(field.Name, field.Type, true)).ToImmutableArray() : fields,
            fields, ImmutableHashSet.Create(OperatorHost.Web),
            read ? ["Operator.Read"] : ["Operator.Read", "Operator.Write"],
            !read, read ? OperatorRetrySafety.Idempotent : OperatorRetrySafety.Never);
    }
}
