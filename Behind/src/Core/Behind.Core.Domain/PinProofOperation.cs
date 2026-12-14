using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain;

public enum PinProofOperation
{
    Create,
    Change,
    Remove
}

public static class PinProofOperations
{
    public static Option<PinProofOperation> Parse(string value) =>
        value switch
        {
            "create" => PinProofOperation.Create,
            "change" => PinProofOperation.Change,
            "remove" => PinProofOperation.Remove,
            _ => None
        };

    public static string Value(PinProofOperation operation) =>
        operation switch
        {
            PinProofOperation.Create => "create",
            PinProofOperation.Change => "change",
            PinProofOperation.Remove => "remove",
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
}
