using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Common.Database;

public static class SensiblePropertyExtensions
{
    private const string SensibleAnnotation = "Behind:Sensible";

    public static PropertyBuilder<T> IsSensible<T>(this PropertyBuilder<T> builder)
    {
        builder.HasAnnotation(SensibleAnnotation, true);
        return builder;
    }

    public static bool IsSensible(this IReadOnlyPropertyBase property) =>
        property.PropertyInfo?.IsSensible == true || property.FindAnnotation(SensibleAnnotation)?.Value is true;
}
