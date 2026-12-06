using System.ComponentModel;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Behind.Operator.Database.Converters;

public sealed class OperatorEntityValueConverter() : ValueConverter<OperatorEntityDocument, string>(
    value => Serialize(value), json => Deserialize(json))
{
    public static ValueComparer<OperatorEntityDocument> Comparer { get; } = new(
        (left, right) => Serialize(left!) == Serialize(right!),
        value => Serialize(value).GetHashCode(),
        value => Deserialize(Serialize(value)));

    public static string Serialize(OperatorEntityDocument value) =>
        TypeDescriptor.GetConverter(typeof(OperatorEntityDocument)).ConvertToInvariantString(value)
        ?? throw new InvalidOperationException("A persisted entity is required.");

    public static OperatorEntityDocument Deserialize(string json) =>
        (OperatorEntityDocument)(TypeDescriptor.GetConverter(typeof(OperatorEntityDocument)).ConvertFromInvariantString(json)
            ?? throw new InvalidOperationException("A persisted entity is required."));
}
