using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Common.Database;

public static class SensiblePropertyExtensions
{
    private const string SensibleAnnotation = "Behind:Sensible";

    extension<T>(PropertyBuilder<T> builder)
    {
        public PropertyBuilder<T> IsSensible()
        {
            builder.HasAnnotation(SensibleAnnotation, true);
            return builder;
        }
    }

    extension(IReadOnlyPropertyBase property)
    {
        public bool IsSensible() =>
            property.PropertyInfo?.IsSensible == true || property.FindAnnotation(SensibleAnnotation)?.Value is true;
    }
}
