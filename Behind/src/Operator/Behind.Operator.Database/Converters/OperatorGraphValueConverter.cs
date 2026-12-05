using System.ComponentModel;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Behind.Operator.Database.Converters;

public sealed class OperatorGraphValueConverter() : ValueConverter<OperatorGraphDocument, string>(
    value => Serialize(value), json => Deserialize(json))
{
    public static ValueComparer<OperatorGraphDocument> Comparer { get; } = new(
        (left, right) => Serialize(left!) == Serialize(right!),
        value => Serialize(value).GetHashCode(),
        value => Deserialize(Serialize(value)));

    public static string Serialize(OperatorGraphDocument value) =>
        TypeDescriptor.GetConverter(typeof(OperatorGraphDocument)).ConvertToInvariantString(value)
        ?? throw new InvalidOperationException("A persisted graph bundle is required.");

    public static OperatorGraphDocument Deserialize(string json) =>
        (OperatorGraphDocument)(TypeDescriptor.GetConverter(typeof(OperatorGraphDocument)).ConvertFromInvariantString(json)
            ?? throw new InvalidOperationException("A persisted graph bundle is required."));
}
