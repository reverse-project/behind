using System.ComponentModel;
using System.Text.Json;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Behind.Operator.Database.Converters;

public sealed class OperatorGraphValueConverter() : ValueConverter<OperatorGraphMapDocument, string>(
    value => Serialize(value), json => Deserialize(json))
{
    public static ValueComparer<OperatorGraphMapDocument> Comparer { get; } = new(
        (left, right) => Serialize(left!) == Serialize(right!),
        value => Serialize(value).GetHashCode(),
        value => Deserialize(Serialize(value)));

    public static string Serialize(OperatorGraphMapDocument value) =>
        TypeDescriptor.GetConverter(typeof(OperatorGraphMapDocument)).ConvertToInvariantString(value)
        ?? throw new InvalidOperationException("A persisted graph map is required.");

    public static OperatorGraphMapDocument Deserialize(string json) =>
        (OperatorGraphMapDocument)(TypeDescriptor.GetConverter(typeof(OperatorGraphMapDocument)).ConvertFromInvariantString(json)
            ?? throw new JsonException("A persisted graph map is required."));
}
