namespace Behind.Common;

using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Common.Converters;

public static class JsonSerializationExtensions
{
    extension(JsonSerializerOptions options)
    {
        public JsonSerializerOptions WithSensitiveContext(
            SensitiveContext? context)
        {
            if (context is null || !context.IsActive)
            {
                return options;
            }

            if (!options.Converters.OfType<SensibleJsonConverterFactory>().Any())
            {
                options.Converters.Add(new SensibleJsonConverterFactory());
            }

            return options;
        }
    }
}
